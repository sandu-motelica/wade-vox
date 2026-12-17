"""Relevance scoring and deduplication.

The scorer answers one question: of the phrases this page contains, which would a
reader want in their vocabulary? Frequency alone answers it badly -- the most frequent
noun phrase on most pages is something like "the user" -- so frequency is only one of
six signals, and it is deliberately dampened.

Every weight below is stated once, sums to 1.0, and is reported per term in
`scoreParts`, so a user who disagrees with a score can see which signal caused it.
This is also why the explanation is generated from the same numbers rather than
written separately: they cannot drift apart.
"""

from __future__ import annotations

import math

from .language import strip_diacritics
from .terms import Term, normalize_key

WEIGHTS = {
    "frequency": 0.29,    # how often, with sharply diminishing returns
    "position": 0.14,     # terms introduced early are usually the subject
    "structure": 0.24,    # headings and the title are the author's own emphasis
    "specificity": 0.20,  # multi-word phrases are more useful than bare nouns
    "distribution": 0.09, # spread across the page, not confined to one paragraph
    "entity": 0.04,       # a recognised organisation, product or work
}

# The entity weight was chosen by sweeping it against the annotated gold set rather
# than picked. Measured on those four pages:
#
#   weight   EN F1@20   EN entity coverage
#   0.00     0.575      0.095
#   0.04     0.575      0.190
#   0.08     0.562      0.381
#   0.12     0.529      0.429
#
# 0.04 is the largest value that costs nothing on the English core terms. Higher
# values buy real entity coverage, which is what the Wikidata and DBpedia linking
# consumes, and the cost is recorded here so the trade is a decision and not a
# forgotten default.

assert abs(sum(WEIGHTS.values()) - 1.0) < 1e-9, "scoring weights must sum to 1.0"


def score_terms(terms: dict[str, Term], block_count: int, title: str | None) -> None:
    """Assigns a score in [0,1] to every term, in place.

    The range matters beyond tidiness: `vox:extractionScore` is constrained to [0,1]
    by the SHACL shape, so a score outside it is rejected at write time rather than
    stored wrong.
    """
    if not terms:
        return

    max_frequency = max(t.frequency for t in terms.values())
    blocks = max(block_count, 1)

    for term in terms.values():
        # Logarithmic, so the tenth mention adds far less than the second. Without
        # this, one repeated navigation label outranks the page's actual subject.
        frequency = math.log1p(term.frequency) / math.log1p(max_frequency) if max_frequency > 1 else 1.0

        # Where the term first appears, as a fraction of the document.
        position = 1.0 - min(term.first_block / blocks, 1.0)

        structure = 0.0
        if term.in_title:
            structure += 0.6
        if term.in_heading:
            structure += 0.4
        structure = min(structure, 1.0)

        # Two- and three-word phrases are the sweet spot: "knowledge graph" is a term,
        # "graph" is a word, and four-word phrases are usually sentence fragments.
        specificity = {1: 0.35, 2: 1.0, 3: 0.85, 4: 0.5}.get(term.word_count, 0.3)

        distinct_blocks = len({o.block_index for o in term.occurrences})
        distribution = min(distinct_blocks / min(blocks, 8), 1.0) if blocks else 0.0

        # A recognised entity is worth surfacing even when it is mentioned once,
        # because a single mention of "DBpedia" is more useful to a reader -- and far
        # more linkable to a knowledge base -- than a fourth mention of "data".
        # Frequency cannot express that, which is why it is a separate signal.
        parts = {
            "frequency": frequency,
            "position": position,
            "structure": structure,
            "specificity": specificity,
            "distribution": distribution,
            "entity": 1.0 if term.is_entity else 0.0,
        }

        term.score = round(sum(WEIGHTS[k] * v for k, v in parts.items()), 4)
        term.score_parts = {k: round(v, 3) for k, v in parts.items()}

        # Guard rather than trust: the SHACL shape will reject anything outside [0,1],
        # and failing here gives a better message than failing at write time.
        assert 0.0 <= term.score <= 1.0, f"score {term.score} outside [0,1] for {term.normalized}"


def explain(term: Term) -> str:
    """A sentence naming the two signals that contributed most to this score.

    Generated from the same numbers the score uses, so the explanation cannot
    describe a scoring rule that is no longer in force.
    """
    ranked = sorted(
        ((k, WEIGHTS[k] * v) for k, v in term.score_parts.items()),
        key=lambda kv: kv[1], reverse=True,
    )
    phrases = {
        "frequency": f"appears {term.frequency}×",
        "position": "introduced early in the page",
        "structure": "used in the title or a heading",
        "specificity": f"a {term.word_count}-word phrase",
        "distribution": f"spread over {len({o.block_index for o in term.occurrences})} blocks",
        "entity": "a named organisation, product or work",
    }
    top = [phrases[k] for k, contribution in ranked[:2] if contribution > 0.01]
    return "; ".join(top) if top else "weak signals only"


def deduplicate(terms: dict[str, Term], keep_substring_ratio: float = 0.8) -> dict[str, Term]:
    """Removes terms that are redundant given a longer term already present.

    "graph" is dropped when nearly all of its occurrences are inside "knowledge
    graph", but kept when it also stands on its own. The ratio is what makes this a
    judgement rather than a blanket rule: a word that appears independently often
    enough is its own term, and deleting it would lose a real concept.

    Also folds spellings that differ only in diacritics, which is the single most
    common duplicate in Romanian text.
    """
    # Fold diacritic variants first: 'știință' and 'stiinta' are one term, and the
    # richer spelling wins as the display form because it is the correct one.
    #
    # The same pass folds an English plural that the lemmatizer left alone. spaCy
    # tags the capitalised "Knowledge Graphs" as a proper noun and so lemmatizes it
    # to itself, while lower-case "knowledge graphs" becomes "knowledge graph" --
    # producing two entries for one term, which on the English Wikipedia article was
    # the single most visible extraction defect.
    folded: dict[str, Term] = {}
    for key, term in terms.items():
        fold_key = _fold_key(strip_diacritics(key), term.language, terms)
        existing = folded.get(fold_key)
        if existing is None:
            folded[fold_key] = term
            continue

        _absorb(existing, term)

    # Second fold, on the text the page actually used.
    #
    # A capitalised phrase is tagged as a proper noun and lemmatized to itself, so
    # "Baze de date" and "baze de date" reach this point as two terms with two
    # different lemma keys. Romanian plurals are irregular (bază/baze, dată/date), so
    # no suffix rule can join them -- but their surface forms are identical once case
    # is removed, and that is the evidence used here. This runs for every language.
    by_surface: dict[str, Term] = {}
    for term in folded.values():
        surface_key = normalize_key(term.display, term.language)
        existing = by_surface.get(surface_key)
        if existing is None:
            by_surface[surface_key] = term
            continue
        _absorb(existing, term)

    by_length = sorted(by_surface.values(), key=lambda t: len(t.normalized), reverse=True)
    survivors: dict[str, Term] = {}

    for term in by_length:
        contained_in = [
            longer for longer in survivors.values()
            if term.normalized != longer.normalized
            and _is_word_subphrase(term.normalized, longer.normalized)
        ]

        if contained_in:
            # Coverage is positional, not a frequency comparison.
            #
            # Summing the longer phrases' frequencies answers a different question
            # and answers it wrongly: on the MDN HTTP page "protocol" occurs six
            # times, and the five phrase occurrences around it ("client-server
            # protocol", "extensible protocol", ...) summed to more than the
            # threshold, so the page's central term was deleted outright -- even
            # though it also stands alone in the first sentence.
            #
            # What the rule is for is whether the short term ever appears on its
            # own, and the occurrences carry the character offsets that say so.
            longer_spans = [
                (occurrence.char_start, occurrence.char_start + len(occurrence.surface))
                for longer in contained_in
                for occurrence in longer.occurrences
                if occurrence.char_start >= 0
            ]

            own = [
                (occurrence.char_start, occurrence.char_start + len(occurrence.surface))
                for occurrence in term.occurrences
                if occurrence.char_start >= 0
            ]

            if own:
                covered = sum(
                    1 for start, end in own
                    if any(outer_start <= start and end <= outer_end
                           for outer_start, outer_end in longer_spans))
                stands_alone = len(own) - covered

                # A head noun is a term in its own right when the page uses it at
                # least once by itself and uses it at least as often as any phrase
                # built on it. "protocol" on the MDN HTTP page: six mentions, one
                # bare, against "client-server protocol" with two -- it is what the
                # page is about. "graph" on the knowledge-graph article: a handful of
                # bare mentions against dozens of "knowledge graph" -- it is a
                # fragment, and it is dropped.
                busiest = max((longer.frequency for longer in contained_in), default=0)
                if stands_alone >= 1 and term.frequency >= busiest:
                    survivors[term.normalized] = term
                    continue

                if covered >= len(own) * keep_substring_ratio:
                    continue
            elif sum(l.frequency for l in contained_in) >= term.frequency * keep_substring_ratio:
                # No offsets (a term assembled purely by folding): fall back to the
                # frequency comparison rather than keeping everything.
                continue

        survivors[term.normalized] = term

    return survivors


def _absorb(keeper: Term, absorbed: Term) -> None:
    """Merges one term into another, keeping every occurrence and surface form."""
    keeper.occurrences.extend(absorbed.occurrences)
    for surface, count in absorbed.surfaces.items():
        keeper.surfaces[surface] = keeper.surfaces.get(surface, 0) + count
    keeper.in_heading = keeper.in_heading or absorbed.in_heading
    keeper.in_title = keeper.in_title or absorbed.in_title
    keeper.is_entity = keeper.is_entity or absorbed.is_entity
    keeper.first_block = min(keeper.first_block, absorbed.first_block)


def _fold_key(key: str, language: str, terms: dict[str, Term]) -> str:
    """The key under which variants of one term are merged.

    For English, a trailing plural on the final word is removed *only when the
    singular form is itself present among the extracted terms*. That condition is
    what makes this safe: "glasses" is not folded to "glass" unless the page really
    talks about both, and an unrelated word ending in 's' is never truncated on a
    guess.
    """
    if language != "en" or not key.endswith("s") or len(key) < 4:
        return key

    words = key.split()
    last = words[-1]

    # "-ies" -> "-y" (entities/entity), otherwise drop a plain trailing "s".
    singulars = []
    if last.endswith("ies") and len(last) > 4:
        singulars.append(last[:-3] + "y")
    if not last.endswith("ss"):
        singulars.append(last[:-1])

    for singular in singulars:
        candidate = " ".join(words[:-1] + [singular])
        if candidate in terms:
            return candidate

    return key


def _is_word_subphrase(short: str, long: str) -> bool:
    """True when `short` appears inside `long` on word boundaries.

    Word boundaries, not plain substring: without this, "rate" is judged redundant
    given "corporate", which is simply wrong.
    """
    short_words = short.split()
    long_words = long.split()
    if len(short_words) >= len(long_words):
        return False
    return any(
        long_words[i:i + len(short_words)] == short_words
        for i in range(len(long_words) - len(short_words) + 1)
    )
