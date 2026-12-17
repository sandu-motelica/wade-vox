"""Language detection for Romanian and English.

A classifier rather than a library, for a reason that matters here: the general
language-detection packages are trained on well-formed prose and do badly on the
short, noisy, heading-heavy text that comes out of a web page. They also strip
diacritics inconsistently, which is exactly the signal that separates Romanian from
everything else.

Romanian is detected on three independent signals, so a page that has lost its
diacritics -- very common, and the usual failure mode of naive detectors -- is still
recognised from its function words and morphology.
"""

from __future__ import annotations

import re
import unicodedata
from dataclasses import dataclass

# Characters that occur in Romanian and in essentially no English text. The
# comma-below forms (U+0218/U+0219 S, U+021A/U+021B T) are the correct Romanian
# letters; the cedilla forms (U+015E/U+015F, U+0162/U+0163) are the legacy Turkish
# code points that older documents and fonts still use. Both are accepted on input
# and normalised on output, because a user typing one must match text containing
# the other.
ROMANIAN_DIACRITICS = "ăâîșțĂÂÎȘȚşţŞŢ"

# Closed-class words. Function words are the strongest cheap signal for language:
# they are frequent, short, and almost never shared between these two languages.
ROMANIAN_MARKERS = frozenset("""
si sau dar daca pentru care este sunt are avea fost fi fie prin despre dupa inainte
cand unde cum cat ceea aceasta acesta acestea acestia acel acea acele aceia unui unei
unor catre asupra impotriva datorita multumita conform potrivit precum decat doar
numai chiar insa totusi asadar deci prin intre peste sub langa fara pana nu mai foarte
toate toti toata tot fiecare orice oricare cineva ceva nimic nimeni se isi sa al ai ale
lui ei lor nostru nostri vostru meu mea mele tale sale
""".split())

ENGLISH_MARKERS = frozenset("""
the and or but if for which is are has have was been be with from about after before
when where how what this that these those a an of to in on at by as it its their our
your his her they them we you not no more very all each any some none nobody itself
there here than then so because however therefore while during through between among
""".split())

# Romanian morphology: enclitic definite articles and verb endings. These catch
# Romanian text that has lost its diacritics and happens to avoid function words,
# which is the case for many technical headings.
ROMANIAN_SUFFIXES = (
    "ului", "ilor", "elor", "area", "arii", "atia", "ația", "iunea", "iunii",
    "ează", "eaza", "esc", "ește", "este", "ând", "and", "ind", "ându", "andu",
)

MIN_CONFIDENT_TOKENS = 12


@dataclass(frozen=True)
class LanguageVerdict:
    """What the detector concluded, and how sure it is.

    `confident` is separate from `score` on purpose. A three-word heading can score
    1.0 and still be a guess; the caller needs to know the difference, because an
    unconfident verdict is where the page's declared language should win.
    """

    language: str
    score: float
    confident: bool
    romanian_signals: int
    english_signals: int
    token_count: int
    reason: str

    def as_dict(self) -> dict:
        return {
            "language": self.language,
            "score": round(self.score, 3),
            "confident": self.confident,
            "romanianSignals": self.romanian_signals,
            "englishSignals": self.english_signals,
            "tokenCount": self.token_count,
            "reason": self.reason,
        }


def strip_diacritics(text: str) -> str:
    """Romanian text with its diacritics removed, for matching only.

    Never used for storage or display: 'ştiinţă' and 'știință' must match a query for
    'stiinta', but what is stored is the form the page actually used.
    """
    decomposed = unicodedata.normalize("NFD", text)
    without_marks = "".join(c for c in decomposed if not unicodedata.combining(c))
    return unicodedata.normalize("NFC", without_marks)


def normalize_romanian(text: str) -> str:
    """Maps the legacy cedilla code points onto the correct comma-below letters.

    Romanian s-comma (U+0219) and s-cedilla (U+015F) look nearly identical and are
    routinely mixed within a single page. Without this, 'ştiinţă' and 'știință' are two
    different terms in the vocabulary, which is wrong: they are the same word.
    """
    return (text
            .replace("ş", "ș").replace("Ş", "Ș")   # s-cedilla -> s-comma
            .replace("ţ", "ț").replace("Ţ", "Ț"))  # t-cedilla -> t-comma


_WORD = re.compile(r"[^\W\d_]+", re.UNICODE)


def tokenize_words(text: str) -> list[str]:
    return _WORD.findall(text.lower())


def detect(text: str, declared: str | None = None) -> LanguageVerdict:
    """Detects the language, reconciling the result with what the page declared.

    The page's declaration is a weak input, not an override. Pages are mislabelled
    often enough -- a Romanian article on an English CMS saying lang="en" -- that
    trusting it would silently route Romanian text through the English pipeline, where
    it would be lemmatized into nonsense.
    """
    words = tokenize_words(text)
    total = len(words)

    if total == 0:
        return LanguageVerdict(
            language=declared or "en", score=0.0, confident=False,
            romanian_signals=0, english_signals=0, token_count=0,
            reason="no words to analyse; fell back to the declared language",
        )

    diacritic_hits = sum(1 for c in text if c in ROMANIAN_DIACRITICS)
    ro_markers = sum(1 for w in words if strip_diacritics(w) in ROMANIAN_MARKERS)
    en_markers = sum(1 for w in words if w in ENGLISH_MARKERS)
    ro_suffixes = sum(
        1 for w in words
        if len(w) > 4 and any(strip_diacritics(w).endswith(s) for s in ROMANIAN_SUFFIXES)
    )

    # Diacritics are decisive but rate-limited: a single stray 'â' in an English page
    # must not outvote fifty English function words.
    diacritic_rate = diacritic_hits / max(total, 1)
    ro_score = (ro_markers / total) * 2.0 + min(diacritic_rate * 4.0, 1.5) + (ro_suffixes / total) * 1.5
    en_score = (en_markers / total) * 2.0

    romanian_signals = ro_markers + ro_suffixes + min(diacritic_hits, total)
    english_signals = en_markers

    if ro_score == 0 and en_score == 0:
        return LanguageVerdict(
            language=declared or "en", score=0.0, confident=False,
            romanian_signals=0, english_signals=0, token_count=total,
            reason="no language markers found; fell back to the declared language",
        )

    language = "ro" if ro_score > en_score else "en"
    winner, loser = max(ro_score, en_score), min(ro_score, en_score)
    score = winner / (winner + loser) if (winner + loser) > 0 else 0.0

    confident = total >= MIN_CONFIDENT_TOKENS and score >= 0.65

    if not confident and declared in ("ro", "en"):
        reason = (f"signals were weak ({total} words, margin {score:.2f}); "
                  f"used the declared language '{declared}'")
        return LanguageVerdict(
            language=declared, score=score, confident=False,
            romanian_signals=romanian_signals, english_signals=english_signals,
            token_count=total, reason=reason,
        )

    reason = (f"{romanian_signals} Romanian signal(s) vs {english_signals} English "
              f"over {total} words")
    if diacritic_hits:
        reason += f"; {diacritic_hits} Romanian diacritic(s)"

    return LanguageVerdict(
        language=language, score=score, confident=confident,
        romanian_signals=romanian_signals, english_signals=english_signals,
        token_count=total, reason=reason,
    )


# Romanian marks the definite article as a suffix on the noun -- "graf" / "graful",
# "grafuri" / "grafurile" -- and spaCy's Romanian lemmatizer frequently leaves it
# attached. Left alone, "graful de cunoștințe" and "graf de cunoștințe" become two
# separate vocabulary entries, which is the single most visible quality problem in
# Romanian extraction.
#
# Ordered longest-first so "grafurile" loses "urile" rather than "le". Each entry is
# a suffix and the minimum length the word must have before it is stripped; the
# minimums are what stop short words being eaten ("sul", "ale", "cele").
# Longest first, because the first match wins.
#
# The point of this table is not to produce a dictionary stem — it is to map every
# inflection of one word to the *same* key. "ele" and "elor" were removed because they
# take the plural marker with them: "bazele" became "baz" while plain "baze" stayed
# "baze", so the two never merged. The article there is "le" and "lor", and stripping
# just those gives "baze" from both.
#
# The "uri" family is the exception that keeps its own entries: "grafuri", "grafurile"
# and "grafurilor" all reduce to "graf", which is also what the singular gives.
_DEFINITE_ARTICLE_SUFFIXES = (
    ("urilor", 8), ("urile", 7), ("ului", 6), ("uri", 5),
    ("lor", 6), ("lui", 6), ("ul", 5), ("le", 5),
)


def strip_definite_article(word: str) -> str:
    """Removes a Romanian enclitic definite article, conservatively.

    Only clear article suffixes are removed, and only from words long enough that the
    remainder is still a plausible stem. This is a heuristic standing in for a
    Romanian morphological lexicon; it is applied to the *matching key* and to the
    lemma, never to the label shown to the user, so a wrong guess costs a merge that
    did not happen rather than a word displayed incorrectly.
    """
    lowered = word.lower()
    for suffix, minimum in _DEFINITE_ARTICLE_SUFFIXES:
        if len(lowered) >= minimum and lowered.endswith(suffix):
            stem = lowered[: -len(suffix)]
            if len(stem) >= 3:
                return stem
    return lowered
