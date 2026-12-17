"""Language detection tests.

The cases that matter are the ones a naive detector gets wrong: Romanian without
diacritics, short text, and pages that declare the wrong language.
"""

import pytest

from app.language import (LanguageVerdict, detect, normalize_romanian,
                          strip_definite_article, strip_diacritics)


def test_english_prose_is_detected():
    verdict = detect("The Semantic Web is an extension of the Web through standards "
                     "set by the World Wide Web Consortium for linked data.")
    assert verdict.language == "en"
    assert verdict.confident


def test_romanian_prose_is_detected():
    verdict = detect("Web-ul semantic este o extensie a web-ului prin standarde "
                     "stabilite pentru date legate și interogări structurate.")
    assert verdict.language == "ro"
    assert verdict.confident


def test_romanian_without_diacritics_is_still_detected():
    """The usual failure of naive detectors, and common in real Romanian pages."""
    verdict = detect("Graful de cunostinte reprezinta o retea de entitati si "
                     "relatiile dintre ele in care informatiile sunt structurate.")
    assert verdict.language == "ro"
    assert verdict.romanian_signals > 0


def test_a_mislabelled_page_is_detected_from_its_text_not_its_declaration():
    """A Romanian page served with lang="en" must not go through the English model."""
    verdict = detect(
        "Interogarea SPARQL permite extragerea informațiilor dintr-un depozit de "
        "triplete folosind un limbaj de interogare standardizat pentru date legate.",
        declared="en")
    assert verdict.language == "ro"


def test_short_text_defers_to_the_declaration_and_says_so():
    verdict = detect("Date legate", declared="ro")
    assert verdict.language == "ro"
    assert not verdict.confident
    assert "declared" in verdict.reason


def test_empty_text_does_not_crash():
    verdict = detect("", declared=None)
    assert verdict.language == "en"
    assert not verdict.confident
    assert verdict.token_count == 0


@pytest.mark.parametrize("cedilla,comma", [("ştiinţă", "știință"), ("Ţara", "Țara")])
def test_legacy_cedilla_letters_are_normalised_to_comma_below(cedilla, comma):
    """Both spellings occur on real pages and must become one term, not two."""
    assert normalize_romanian(cedilla) == comma


def test_diacritics_are_folded_for_matching_only():
    assert strip_diacritics("știință") == "stiinta"
    assert strip_diacritics("întrebări") == "intrebari"


@pytest.mark.parametrize("word,stem", [
    ("grafurile", "graf"), ("graful", "graf"), ("modelului", "model"),
])
def test_enclitic_definite_articles_are_stripped(word, stem):
    assert strip_definite_article(word) == stem


@pytest.mark.parametrize("word", ["sul", "ale", "cele", "graf", "model"])
def test_short_words_are_not_eaten_by_the_article_stripper(word):
    """Over-stripping would silently merge unrelated terms."""
    assert strip_definite_article(word) == word.lower()


ARTICLE_PAIRS = [
    ("baze", "bazele"),
    ("baze", "bazelor"),
    ("limbaj", "limbajul"),
    ("limbaj", "limbajului"),
    ("limbaje", "limbajele"),
    ("graf", "graful"),
    ("grafuri", "grafurile"),
    ("grafuri", "grafurilor"),
    ("date", "datele"),
]


@pytest.mark.parametrize("bare,articulated", ARTICLE_PAIRS)
def test_articulated_and_bare_forms_fold_to_one_key(bare, articulated):
    """The table must be self-consistent, which is the whole point of it.

    An earlier version listed "ele" and "elor", which removed the plural marker along
    with the article: "bazele" became "baz" while plain "baze" stayed "baze", so the
    two never merged and the page showed the same word twice. The stem does not have
    to be a dictionary word — it has to be the *same* stem for every inflection.
    """
    assert strip_definite_article(articulated) == strip_definite_article(bare)


@pytest.mark.parametrize("word", ["sul", "ale", "cele", "mele", "ele", "le"])
def test_short_words_are_not_mistaken_for_articles(word):
    """A minimum length per suffix is what stops "cele" being stripped to "c"."""
    assert strip_definite_article(word) == word
