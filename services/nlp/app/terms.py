"""Term extraction: turning a page's text into candidate vocabulary entries.

What counts as a term here is a *noun phrase a person would look up* -- "knowledge
graph", "interogare SPARQL" -- not every noun and not every frequent word. Three
things decide it: part-of-speech shape, how the phrase distributes across the
document, and whether its parts already appear as a longer phrase.

Lemmatization is done per language with that language's model. Romanian is
morphologically rich: "interogari", "interogarea", "interogarii" and "interogări" are
one term, and collapsing them is the difference between a vocabulary and a word list.
"""

from __future__ import annotations

import math
import re
from collections import defaultdict
from dataclasses import dataclass, field

from .language import normalize_romanian, strip_definite_article, strip_diacritics

# Phrases of these shapes are terms; anything else is not. Expressed over coarse
# POS tags so the same rule works for both models.
ALLOWED_PHRASE_HEADS = {"NOUN", "PROPN"}
ALLOWED_PHRASE_PARTS = {"NOUN", "PROPN", "ADJ"}

# Words that are nouns but carry no topic: they produce terms like "the following
# section" that nobody wants in a vocabulary. Kept per language.
STOP_NOUNS = {
    "en": frozenset("""
    thing things way ways part parts kind kinds sort form lot lots number
    amount example examples case cases section chapter page pages article figure
    item items list order time times year years day days today point points fact facts
    result results reason reasons use uses name names set sets
    level levels place places area areas end start side
    version versions step steps view views line lines word words term terms
    overview content answer answers
    """.split()),
    # "tabel", "utilizator", "tip" and "valoare" were in this list and are ordinary
    # database vocabulary -- on the Romanian "Bază de date" article they are exactly
    # what a reader wants, and the stop list was deleting them. A word is furniture
    # because of what it does in a sentence, not because it is common.
    "ro": frozenset("""
    lucru lucruri mod moduri parte parti fel feluri forma forme
    exemplu exemple caz cazuri sectiune sectiuni capitol pagina pagini articol figura
    lista ordine timp timpuri an ani zi zile azi punct puncte
    fapt fapte rezultat rezultate motiv motive folosire utilizare
    nume set seturi nivel nivele loc locuri zona zone capat inceput sfarsit
    versiune versiuni pas pasi vedere linie linii cuvant cuvinte termen termeni
    conditie conditii conditiile afacere afaceri ocazie ocazii glob globul
    solutie solutii principiu principii totalitate abordare abordari
    extindere extinderi regasire sarcina sarcini ajutor ajutorul predilectie
    """.split()),
}

# Romanian noun phrases are head-initial, and a small set of nouns take a complement
# that carries all the meaning: "posibilitatea programatorului" is about the
# programmer, "modalitate de stocare" is about storage. Keeping the whole phrase puts
# furniture at the top of the list and hides the term the reader wants. The phrase is
# dropped; its complement is emitted separately and competes on its own merits.
LIGHT_HEADS = {
    "ro": frozenset("""
    posibilitate posibilitatea disponibilitate disponibilitatea modalitate modalitatea
    cantitate cantitati cantitatea gestiune gestiunea prezenta prezenta lipsa lipsa
    multime multimea varietate varietatea totalitate totalitatea majoritate majoritatea
    ansamblu ansamblul numar numarul serie seria gama gama scop scopul
    """.split()),
    "en": frozenset("""
    amount quantity presence absence majority variety range series lack
    """.split()),
}

# Adjectives that evaluate or date a noun rather than classify it. "complete document",
# "Recent developments" and "notable applications" are not terminology; the noun alone
# is. They are stripped from the front of a phrase, not used to reject it, so
# "linked open data" and "free-form semantics" survive untouched.
NON_CLASSIFYING_ADJECTIVES = {
    "en": frozenset("""
    complete individual recent notable traditional various different several many
    other same whole entire main important simple common certain particular new old
    good better best large small great high low early late actual true possible
    numerous additional further overall general typical usual modern current
    """.split()),
    "ro": frozenset("""
    intreg intreaga intregul intregii complet completa diferit diferita diferite
    diverse numeroase multe putine alte alta altul acelasi aceeasi important
    importanta importante simplu simpla simple nou noua noi vechi bun buna mare mic
    mica principal principala principalele obisnuit obisnuita tipic tipica actual
    actuala curent curenta general generala
    """.split()),
}

# Entity labels worth keeping as vocabulary. PERSON is deliberately absent: people
# are not vocabulary, and VoX keeps personal data out of the graph. The numeric and
# temporal labels (DATE, CARDINAL, PERCENT, MONEY, QUANTITY, ORDINAL, TIME) say
# nothing about a page's subject.
ENTITY_LABELS = frozenset({
    "ORG", "PRODUCT", "WORK_OF_ART", "EVENT", "LAW", "LANGUAGE", "NORP",
    "FAC", "GPE", "LOC",
})

MIN_TERM_LENGTH = 3
MAX_PHRASE_WORDS = 4
MAX_TERM_LENGTH = 80
CONTEXT_LIMIT = 500   # matches the SHACL ceiling on vox:context


@dataclass
class Occurrence:
    """One appearance of a term, with enough context to judge it."""

    surface: str
    context: str
    block_index: int
    block_kind: str
    heading_level: int | None
    char_start: int = -1


@dataclass
class Term:
    normalized: str
    lemma: str
    language: str
    surfaces: dict[str, int] = field(default_factory=dict)
    occurrences: list[Occurrence] = field(default_factory=list)
    word_count: int = 1
    in_title: bool = False
    is_entity: bool = False
    in_heading: bool = False
    first_block: int = 10**9
    score: float = 0.0
    score_parts: dict[str, float] = field(default_factory=dict)

    @property
    def frequency(self) -> int:
        return len(self.occurrences)

    @property
    def display(self) -> str:
        """The surface form seen most often -- what the page itself calls this.

        Preferred over the lemma for display, because a lemma is a normalization
        artefact ("interogare") where the page says something a reader recognises
        ("interogari SPARQL"). The lemma is kept for matching.
        """
        if not self.surfaces:
            return self.normalized
        return max(self.surfaces.items(), key=lambda kv: (kv[1], -len(kv[0])))[0]


def normalize_key(text: str, language: str) -> str:
    """The key two spellings of the same term must share.

    Diacritics are folded for the *key only*. Romanian web text mixes 'știință',
    'ştiinţă' and 'stiinta' freely, and they are one term; but the stored label keeps
    whatever the page wrote, so nothing is lost.
    """
    text = normalize_romanian(text.strip().lower())
    text = re.sub(r"\s+", " ", text)
    if language == "ro":
        text = strip_diacritics(text)
        # Fold the enclitic definite article, so "graful de cunostinte" and
        # "graf de cunostinte" land on the same key and count as one term.
        text = " ".join(strip_definite_article(w) for w in text.split())
    return text


def _clean_surface(text: str) -> str:
    """Trims punctuation and quotes that cling to a phrase from the page."""
    return text.strip(" \t\r\n\"'“”„«»()[]{}.,;:!?-–—/\\|")


def _is_acceptable(phrase: str) -> bool:
    if not (MIN_TERM_LENGTH <= len(phrase) <= MAX_TERM_LENGTH):
        return False
    # At least one letter run of 3+, so "v2", "a b c" and "..." are refused.
    if not re.search(r"[^\W\d_]{3,}", phrase, re.UNICODE):
        return False
    # Refuse anything mostly digits or symbols: version strings, dates, prices.
    letters = sum(1 for c in phrase if c.isalpha())
    return letters >= len(phrase.replace(" ", "")) * 0.6


def _context_for(sentence_text: str, surface: str) -> str:
    """A short, attributable quotation around the term.

    Capped at the same 500 characters the SHACL shape enforces. This is a licensing
    and privacy control as much as a formatting one: VoX stores snippets of pages it
    did not write, and a snippet is defensible where a copy of the page is not.
    """
    text = re.sub(r"\s+", " ", sentence_text).strip()
    if len(text) <= CONTEXT_LIMIT:
        return text

    position = text.lower().find(surface.lower())
    if position < 0:
        return text[:CONTEXT_LIMIT].rsplit(" ", 1)[0] + "…"

    half = CONTEXT_LIMIT // 2
    start = max(0, position - half)
    end = min(len(text), start + CONTEXT_LIMIT)
    snippet = text[start:end].strip()
    return ("…" if start > 0 else "") + snippet + ("…" if end < len(text) else "")


def extract_candidates(doc, blocks, language: str, title: str | None):
    """Collects candidate phrases from a parsed spaCy document.

    `blocks` carries which part of the page each sentence came from, so a term in an
    <h2> can be weighted above the same term in a table cell.
    """
    terms: dict[str, Term] = {}
    stop_nouns = STOP_NOUNS.get(language, frozenset())
    title_key = normalize_key(title, language) if title else ""
    # Read once: spaCy rebuilds the whole string every time doc.text is asked for.
    text = doc.text

    # A capitalised word is often returned by the lemmatizer unchanged: spaCy tags
    # "Baze" in a heading as a noun but lemmatizes it to "Baze", while the same word
    # lower-case in running text lemmatizes correctly to "bază". The vocabulary then
    # holds the term twice, and Romanian plurals being irregular (bază/baze,
    # dată/date) means no suffix rule can repair it.
    #
    # The document itself supplies the repair: the word almost always also appears
    # lower-case somewhere, lemmatized properly. This maps each lower-case form to
    # the lemma the model gave it *there*, and a capitalised token whose own
    # lemmatization was a no-op borrows it. Nothing is guessed -- a form is only
    # rewritten when this page provides the evidence.
    common_lemmas: dict[str, str] = {}
    for token in doc:
        if not token.is_alpha or token.pos_ not in {"NOUN", "ADJ", "PROPN"}:
            continue
        # Only lower-case occurrences are trusted as sources.
        if token.text != token.lower_:
            continue
        lemma = normalize_romanian(token.lemma_.lower())
        common_lemmas.setdefault(normalize_romanian(token.lower_), lemma)

    def lemma_of(token) -> str:
        """The token's lemma, preferring one the document establishes elsewhere."""
        own = normalize_romanian(token.lemma_.lower())
        form = normalize_romanian(token.lower_)

        # Borrow only when this token's own lemmatization did nothing and the token
        # is capitalised -- exactly the case the model gets wrong.
        if own == form and token.text != token.lower_:
            return common_lemmas.get(form, own)

        return own

    # The same phrase is reached twice -- once as a noun chunk, once as a token run --
    # which would count every occurrence double and inflate every frequency. Keyed by
    # character span, so a genuine second mention still counts.
    seen_spans: set[tuple[int, int]] = set()

    def add(phrase_tokens, sent, block, is_entity=False):
        if not phrase_tokens:
            return

        # The surface form is read back from the document by character offset, never
        # rebuilt by joining tokens. Rebuilding drops the characters between filtered
        # tokens: "graph-structured data model" came back as "graphdata model",
        # because the hyphen and the participle were filtered out of the token list.
        first, last = phrase_tokens[0], phrase_tokens[-1]
        start, end = first.idx, last.idx + len(last.text)
        if (start, end) in seen_spans:
            return
        seen_spans.add((start, end))

        surface = _clean_surface(text[start:end])
        if not _is_acceptable(surface):
            return

        words = [t for t in phrase_tokens if not t.is_punct and not t.is_space]

        # Romanian joins a head to its complement with "de" and "a". Those links
        # belong in the lemma -- the term really is "limbaj de programare" -- but they
        # are not words the phrase is *about*, and counting them cut every genitive
        # chain short: "sistem de gestiune a bazelor de date" measured as seven and
        # was refused, so the term never appeared at all.
        content_words = [t for t in words if t.pos_ in ALLOWED_PHRASE_PARTS]
        if not (1 <= len(content_words) <= MAX_PHRASE_WORDS):
            return

        # A single word that is a stop-noun is furniture; a multi-word phrase
        # containing one ("knowledge graph", where "graph" is fine) is not.
        lemma_words = [lemma_of(t) for t in words]
        if len(content_words) == 1 and strip_diacritics(lemma_of(content_words[0])) in stop_nouns:
            return

        lemma = " ".join(lemma_words)
        key = normalize_key(lemma, language)
        if not key or not _is_acceptable(key):
            return

        term = terms.get(key)
        if term is None:
            term = Term(normalized=key, lemma=lemma, language=language,
                        word_count=len(content_words))
            terms[key] = term

        # Once an entity, always an entity: the model may recognise "DBpedia" in one
        # sentence and not the next, and the term should not depend on which mention
        # was seen first.
        term.is_entity = term.is_entity or is_entity

        term.surfaces[surface] = term.surfaces.get(surface, 0) + 1
        term.occurrences.append(Occurrence(
            surface=surface,
            context=_context_for(sent.text, surface),
            block_index=block["index"],
            block_kind=block["kind"],
            heading_level=block.get("headingLevel"),
            char_start=start,
        ))
        term.first_block = min(term.first_block, block["index"])
        if block["kind"] == "Heading":
            term.in_heading = True
        if title_key and key in title_key:
            term.in_title = True

    for sent in doc.sents:
        block = blocks[min(sent._.block_index, len(blocks) - 1)] if blocks else {
            "index": 0, "kind": "Paragraph", "headingLevel": None}

        # Code samples are skipped. On the SPARQL article the example queries put
        # "foaf" and "person" among the highest-scoring terms, which are identifiers
        # from a code listing, not vocabulary a reader wants to learn. The prose on
        # the same page already supplies the real terms.
        if block.get("kind") == "Code":
            continue

        # Named entities first. These are the terms that can be linked to Wikidata
        # and DBpedia, and most are mentioned once, so nothing frequency-based would
        # ever surface them.
        for entity in sent.ents:
            if entity.label_ not in ENTITY_LABELS:
                continue
            tokens = [t for t in entity if not t.is_punct and not t.is_space]
            if not tokens or len(tokens) > MAX_PHRASE_WORDS:
                continue
            if any(_is_function_word(t, language) for t in tokens):
                continue
            add(list(entity), sent, block, is_entity=True)

        # Noun chunks give well-formed phrases where the model supports them.
        # spaCy has no noun-chunk iterator for Romanian (it raises E894), which is
        # precisely why the token-run pass below exists and is not a fallback bolted
        # on afterwards: for Romanian it is the only pass that runs.
        for chunk in _safe_noun_chunks(sent):
            tokens = [t for t in chunk if t.pos_ in ALLOWED_PHRASE_PARTS]
            tokens = _trim_leading_adjectives(tokens, language)
            if not tokens or tokens[-1].pos_ not in ALLOWED_PHRASE_HEADS:
                continue
            if len(tokens) > 1 and _has_light_head(tokens, language):
                continue
            add(tokens, sent, block)

        # Contiguous runs of noun/adjective tokens. This is what catches Romanian
        # genitive constructions ("graf de cunoștințe") that noun_chunks misses, and
        # it is why the Romanian model's weaker chunker is not a blocker.
        run: list = []
        for token in sent:
            # "de ex. Java" produced the term "ex. Java". An abbreviation is never
            # part of a term, and it reliably ends a run.
            if _is_abbreviation(token) or _is_function_word(token, language):
                _flush(run, add, sent, block, language)
                run = []
                continue
            if token.pos_ in ALLOWED_PHRASE_PARTS:
                run.append(token)
                continue
            # Romanian joins head nouns to modifiers with "de"/"a"/"al"; keep the run
            # alive across one such link so the full phrase survives.
            content_so_far = sum(1 for t in run if t.pos_ in ALLOWED_PHRASE_PARTS)
            if (language == "ro" and run and token.lower_ in {"de", "a", "al", "ale", "ai"}
                    and content_so_far < MAX_PHRASE_WORDS):
                run.append(token)
                continue
            _flush(run, add, sent, block, language)
            run = []
        _flush(run, add, sent, block, language)

    return terms


def _crosses_a_clause_boundary(tokens) -> bool:
    """True when the run is two separate arguments of one verb, not one phrase.

    "La prima vedere sarcina poate parea banala" puts `vedere` and `sarcina` side by
    side: the first closes a prepositional phrase, the second opens the subject. They
    are adjacent but unrelated, and "vedere sarcina" was extracted as a term.

    Requiring the run to be a single connected subtree instead looks like the obvious
    test, and it is wrong here: the Romanian model is small and misparses real
    phrases. In "scris in limbaj masina" it attaches `masina` to `program` four words
    away, so a connectivity test throws away a correct term because the parser erred.

    What survives both cases is narrower: two tokens that are each a *direct argument
    of the same verb* are two phrases. That is a statement about sentence structure
    rather than about whether the parse is perfect.
    """
    inside = {token.i for token in tokens}
    arguments: dict[int, int] = {}
    for token in tokens:
        head = token.head
        if head.i in inside or head.pos_ not in {"VERB", "AUX"}:
            continue
        arguments[head.i] = arguments.get(head.i, 0) + 1
    return any(count > 1 for count in arguments.values())


# Function words the Romanian model sometimes tags as nouns, usually when the page
# spells them without diacritics. "Pe lânga tabele" yields the term "lânga tabele"
# because `lânga` (for `lângă`, a preposition) is tagged NOUN and `tabele` is attached
# to it. No tagger confidence fixes this; the word is simply never part of a term.
NEVER_IN_A_TERM = {
    "ro": frozenset("""
    langa lânga lângă dupa după catre către asupra despre pentru prin printre
    impotriva împotriva datorita datorită conform potrivit inainte înainte inapoi
    deasupra dedesubt afara afară inauntru înăuntru fata față cauza cauză
    """.split()),
    "en": frozenset(),
}


def _is_function_word(token, language: str) -> bool:
    return strip_diacritics(token.lower_) in {
        strip_diacritics(w) for w in NEVER_IN_A_TERM.get(language, frozenset())
    }


def _trim_leading_adjectives(tokens, language: str):
    """Drops evaluative adjectives from the front of a phrase."""
    skip = NON_CLASSIFYING_ADJECTIVES.get(language, frozenset())
    index = 0
    while (index < len(tokens) - 1
           and tokens[index].pos_ == "ADJ"
           and strip_diacritics(tokens[index].lower_) in skip):
        index += 1
    return tokens[index:]


def _has_light_head(tokens, language: str) -> bool:
    """True when the phrase is headed by a noun whose complement carries the meaning."""
    light = LIGHT_HEADS.get(language, frozenset())
    if len(tokens) < 2:
        return False

    content = [t for t in tokens if not t.is_punct and not t.is_space]
    if len(content) < 2:
        return False

    # Romanian is head-initial, English head-final.
    head = content[0] if language == "ro" else content[-1]
    return strip_diacritics(head.lower_) in light or strip_diacritics(
        normalize_romanian(head.lemma_.lower())) in light


def _is_abbreviation(token) -> bool:
    """`ex.`, `s.a.m.d.` and friends: punctuation inside a short token."""
    text = token.text
    return len(text) <= 6 and "." in text


def _safe_noun_chunks(sent):
    """The sentence's noun chunks, or nothing when the language has no iterator."""
    try:
        return list(sent.noun_chunks)
    except NotImplementedError:
        return []


def _flush(run, add, sent, block, language="en"):
    """Emits a run of tokens as the longest acceptable phrase, plus its head noun."""
    if not run:
        return
    while run and run[-1].pos_ not in ALLOWED_PHRASE_HEADS:
        run = run[:-1]
    if not run:
        return

    run = _trim_leading_adjectives(run, language)
    if not run:
        return

    content = [t for t in run if not t.is_punct and not t.is_space]
    # Words, not the "de"/"a" links that join them -- see the note in add().
    content_words = [t for t in content if t.pos_ in ALLOWED_PHRASE_PARTS]

    emit_phrase = 1 <= len(content_words) <= MAX_PHRASE_WORDS
    if emit_phrase and len(content_words) > 1:
        # Two independent checks, both about whether this really is one phrase.
        if _crosses_a_clause_boundary(content):
            emit_phrase = False
        elif _has_light_head(content, language):
            emit_phrase = False

    if emit_phrase:
        add(run, sent, block)

    # Also offer the head noun alone, so "SPARQL query language" contributes both the
    # phrase and "query language". The scorer then prefers whichever earns it.
    if len(content_words) > 1 and content_words[-1].pos_ in ALLOWED_PHRASE_HEADS:
        add([content_words[-1]], sent, block)
