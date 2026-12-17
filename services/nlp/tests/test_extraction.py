"""Extraction quality tests.

These assert behaviour a user would notice: that multi-word terms survive, that
inflected forms collapse, that navigation text does not become vocabulary, and that
every score is inside the range SHACL will accept.
"""

import pytest

from app.pipeline import extract


def blocks_from(pairs):
    return [{"index": i, "kind": kind, "text": text, "headingLevel": 1 if kind == "Heading" else None}
            for i, (kind, text) in enumerate(pairs)]


EN_PAGE = blocks_from([
    ("Heading", "Knowledge graph"),
    ("Paragraph", "A knowledge graph is a knowledge base that uses a graph-structured "
                  "data model to integrate data. Knowledge graphs store interlinked "
                  "descriptions of entities."),
    ("Heading", "Semantic Web"),
    ("Paragraph", "The Semantic Web relies on linked data published with the Resource "
                  "Description Framework. A SPARQL query language retrieves information "
                  "from a triple store."),
])

RO_PAGE = blocks_from([
    ("Heading", "Graf de cunoștințe"),
    ("Paragraph", "Un graf de cunoștințe este o bază de cunoștințe care folosește un "
                  "model de date structurat. Grafurile de cunoștințe stochează descrieri "
                  "interconectate ale entităților."),
    ("Heading", "Web semantic"),
    ("Paragraph", "Web-ul semantic se bazează pe date legate. Un limbaj de interogare "
                  "SPARQL extrage informații dintr-un depozit de triplete."),
])


def labels(result):
    return [t["label"].lower() for t in result["terms"]]


def test_english_multi_word_terms_are_extracted():
    result = extract(EN_PAGE, "Knowledge graph", None, None, 30, 0.0)
    assert result["language"] == "en"
    found = labels(result)
    assert "knowledge graph" in found
    assert any("sparql query language" == f for f in found)


def test_romanian_multi_word_terms_are_extracted():
    """Romanian genitive phrases are the case spaCy's chunker cannot do at all."""
    result = extract(RO_PAGE, "Graf de cunoștințe", None, None, 30, 0.0)
    assert result["language"] == "ro"
    found = labels(result)
    assert "graf de cunoștințe" in found
    assert "limbaj de interogare" in found
    assert "depozit de triplete" in found


def test_romanian_inflected_forms_collapse_into_one_term():
    """'Graf', 'Graful' and 'Grafurile de cunoștințe' are one term, not three."""
    result = extract(RO_PAGE, "Graf de cunoștințe", None, None, 30, 0.0)
    graph_terms = [t for t in result["terms"] if "cunoștin" in t["label"].lower()
                   and t["label"].lower().startswith("graf")]
    assert len(graph_terms) == 1, f"expected one merged term, got {[t['label'] for t in graph_terms]}"
    assert graph_terms[0]["frequency"] >= 3


def test_diacritics_are_preserved_in_the_label():
    result = extract(RO_PAGE, "Graf de cunoștințe", None, None, 30, 0.0)
    term = next(t for t in result["terms"] if t["label"].lower().startswith("graf de"))
    assert "ș" in term["label"] and "ț" in term["label"]


def test_the_surface_form_is_the_page_text_not_a_rebuilt_token_join():
    """Rebuilding from filtered tokens produced 'graphdata model'. It must not."""
    result = extract(EN_PAGE, "Knowledge graph", None, None, 40, 0.0)
    for term in result["terms"]:
        assert "graphdata" not in term["label"]
        for form in term["surfaceForms"]:
            assert "graphdata" not in form


def test_frequencies_are_not_double_counted():
    """Noun chunks and token runs both reach the same phrase."""
    result = extract(EN_PAGE, "Knowledge graph", None, None, 40, 0.0)
    term = next(t for t in result["terms"] if t["label"].lower() == "knowledge graph")
    # It appears three times in EN_PAGE: the heading and twice in the paragraph.
    assert term["frequency"] == 3


def test_stop_nouns_do_not_become_terms():
    page = blocks_from([
        ("Heading", "Example"),
        ("Paragraph", "This section shows an example. The user can see the result on "
                      "this page. The example is a thing of a certain kind."),
    ])
    result = extract(page, "Example", None, None, 30, 0.0)
    found = labels(result)
    for noise in ("thing", "kind", "section", "page", "example", "result"):
        assert noise not in found, f"'{noise}' should not be a term"


def test_every_score_is_inside_the_range_shacl_accepts():
    for page, title in ((EN_PAGE, "Knowledge graph"), (RO_PAGE, "Graf de cunoștințe")):
        for term in extract(page, title, None, None, 50, 0.0)["terms"]:
            assert 0.0 <= term["score"] <= 1.0


def test_scores_are_ordered_and_explained():
    result = extract(EN_PAGE, "Knowledge graph", None, None, 20, 0.0)
    scores = [t["score"] for t in result["terms"]]
    assert scores == sorted(scores, reverse=True)
    assert all(t["explanation"] for t in result["terms"])


def test_contexts_respect_the_shacl_length_ceiling():
    """vox:context has sh:maxLength 500; a longer context would be rejected at write."""
    long_page = blocks_from([
        ("Paragraph", "Knowledge graph. " + "This sentence provides padding context. " * 60),
    ])
    for term in extract(long_page, None, None, None, 20, 0.0)["terms"]:
        for occurrence in term["occurrences"]:
            assert len(occurrence["context"]) <= 500


def test_an_explicit_language_overrides_detection_but_detection_is_still_reported():
    result = extract(RO_PAGE, "Graf de cunoștințe", None, "en", 10, 0.0)
    assert result["language"] == "en"
    assert result["languageDetection"]["language"] == "ro"


def test_minimum_score_filters_results():
    everything = extract(EN_PAGE, "Knowledge graph", None, None, 50, 0.0)
    filtered = extract(EN_PAGE, "Knowledge graph", None, None, 50, 0.5)
    assert len(filtered["terms"]) < len(everything["terms"])
    assert all(t["score"] >= 0.5 for t in filtered["terms"])


def test_empty_blocks_do_not_crash():
    result = extract([{"index": 0, "kind": "Paragraph", "text": ""}], None, None, None, 10, 0.0)
    assert result["terms"] == []


def test_english_plurals_merge_when_the_singular_is_also_present():
    """spaCy lemmatizes "Knowledge Graphs" to itself as a proper noun, splitting
    one term in two. The English Wikipedia article showed this plainly."""
    page = blocks_from([
        ("Heading", "Knowledge graph"),
        ("Paragraph", "A knowledge graph stores entities. Knowledge Graphs are built "
                      "from a knowledge graph schema. Knowledge Graphs scale well."),
    ])
    result = extract(page, "Knowledge graph", None, None, 30, 0.0)
    matching = [t for t in result["terms"] if t["normalized"] in ("knowledge graph", "knowledge graphs")]
    assert len(matching) == 1, f"expected one merged term, got {[t['normalized'] for t in matching]}"
    assert matching[0]["frequency"] >= 3


def test_an_unrelated_word_ending_in_s_is_not_truncated():
    """The fold only applies when the singular is genuinely present."""
    page = blocks_from([
        ("Heading", "Analysis"),
        ("Paragraph", "The business process uses a class of access methods. "
                      "The business process is well defined in this analysis."),
    ])
    result = extract(page, "Analysis", None, None, 30, 0.0)
    labels = [t["normalized"] for t in result["terms"]]
    for label in labels:
        assert not label.endswith("clas"), f"'{label}' was wrongly truncated"
        assert not label.endswith("busines"), f"'{label}' was wrongly truncated"


def test_code_blocks_do_not_contribute_terms():
    """Identifiers in a code sample are not vocabulary a reader wants to learn."""
    page = blocks_from([
        ("Heading", "SPARQL queries"),
        ("Paragraph", "A SPARQL query retrieves data from a triple store using patterns."),
        ("Code", "PREFIX foaf: <http://xmlns.com/foaf/0.1/> SELECT ?person WHERE "
                 "{ ?person foaf:name ?name . ?person foaf:mbox ?mbox }"),
    ])
    result = extract(page, "SPARQL queries", None, None, 30, 0.0)
    labels = [t["label"].lower() for t in result["terms"]]
    assert "foaf" not in labels
    assert not any("mbox" in label for label in labels)
    # The prose on the same page still produces its terms.
    assert any("sparql" in label for label in labels)


def test_capitalised_and_lowercase_forms_of_one_term_merge():
    """Romanian plurals are irregular, so this must work on the surface form.

    On the Romanian Wikipedia article for databases, "baze de date" and "Baze de
    date" were extracted as two separate terms with two different lemma keys.
    """
    page = blocks_from([
        ("Heading", "Baze de date"),
        ("Paragraph", "O bază de date este o colecție de date. Baze de date sunt "
                      "folosite pentru stocare. Multe baze de date suportă SQL."),
    ])
    result = extract(page, "Baze de date", None, None, 30, 0.0)
    matching = [t for t in result["terms"] if "baze de date" in t["label"].lower()
                or "bază de date" in t["label"].lower()]
    assert len(matching) == 1, f"expected one merged term, got {[t['label'] for t in matching]}"


# --- P3: noise filtering and entity detection -------------------------------
#
# Each of these pins a defect that the annotated evaluation set surfaced. The
# comments name the page and the term, because a rule with no example behind it
# tends to get tuned away later.


def labels_from(blocks, language):
    result = extract(blocks=blocks, title=blocks[0]["text"], declared_language=language,
                     requested_language=language, limit=40, min_score=0.0)
    return [t["label"].lower() for t in result["terms"]]


def test_two_arguments_of_one_verb_are_not_one_term():
    """`La prima vedere sarcina poate parea banala` produced the term "vedere sarcina".

    The two nouns are adjacent but unrelated: one closes a prepositional phrase, the
    other opens the subject.
    """
    blocks = blocks_from([
        ("Heading", "Bază de date"),
        ("Paragraph", "La prima vedere sarcina poate părea banală. Totuși, o bază de date "
                      "trebuie să stocheze informații pe un suport extern, iar sarcina "
                      "devine complicată când datele sunt accesate simultan."),
    ])

    labels = labels_from(blocks, "ro")

    assert not any("vedere sarcina" in label for label in labels)
    assert any("baza de date" in label or "bază de date" in label for label in labels)


def test_a_mistagged_preposition_never_starts_a_term():
    """`Pe lânga tabele` gave the term "lânga tabele".

    The page writes `lângă` without its diacritic, the model tags it as a noun, and
    the following noun is attached to it -- so the dependency parse agrees with the
    mistake and cannot be used to detect it.
    """
    blocks = blocks_from([
        ("Heading", "Bază de date relațională"),
        ("Paragraph", "Pe lânga tabele, o bază de date relațională mai poate conține "
                      "indecși, proceduri stocate și declanșatori definiți de utilizatori."),
    ])

    labels = labels_from(blocks, "ro")

    assert not any(label.startswith("lânga") or label.startswith("langa") for label in labels)


def test_a_light_head_yields_its_complement_not_the_whole_phrase():
    """"posibilitatea programatorului" is about the programmer, not about possibility."""
    blocks = blocks_from([
        ("Heading", "Limbaj de programare"),
        ("Paragraph", "Un limbaj de programare dă posibilitatea programatorului să "
                      "specifice acțiunile. Programatorul scrie instrucțiuni, iar "
                      "programatorul alege limbajul potrivit pentru sarcina sa."),
    ])

    labels = labels_from(blocks, "ro")

    assert not any("posibilitatea programatorului" in label for label in labels)
    assert any("programator" in label for label in labels)


def test_an_abbreviation_is_not_part_of_a_term():
    """`de ex. Java` produced the term "ex. Java"."""
    blocks = blocks_from([
        ("Heading", "Limbaje interpretate"),
        ("Paragraph", "Altele sunt cu predilecție interpretate, de ex. BASIC, PHP, SQL. "
                      "Multe limbaje moderne combină compilarea cu interpretarea, de "
                      "ex. Java și C#."),
    ])

    labels = labels_from(blocks, "ro")

    assert not any(label.startswith("ex.") or label.startswith("ex ") for label in labels)


def test_an_evaluative_adjective_is_stripped_from_the_front_of_a_phrase():
    """"Recent developments" and "complete document" are not terminology."""
    blocks = blocks_from([
        ("Heading", "An overview of HTTP"),
        ("Paragraph", "A complete document is typically constructed from resources. "
                      "Recent developments in the protocol have changed how a document "
                      "is fetched, and a document is still assembled from resources."),
    ])

    labels = labels_from(blocks, "en")

    assert "complete document" not in labels
    assert "recent developments" not in labels
    assert any("document" in label for label in labels)


def test_a_head_noun_used_on_its_own_is_kept_even_when_phrases_contain_it():
    """"protocol" was deleted from the MDN HTTP page, which is entirely about protocols.

    Deduplication compared the longer phrases' total frequency against the short
    term's, which answers a different question. What matters is whether the term ever
    appears by itself, and the character offsets say so exactly.
    """
    blocks = blocks_from([
        ("Heading", "An overview of HTTP"),
        ("Paragraph", "HTTP is a protocol for fetching resources. It is an extensible "
                      "protocol, a client-server protocol, and an application layer "
                      "protocol sent over TCP. The protocol has evolved over time."),
    ])

    labels = labels_from(blocks, "en")

    assert "protocol" in labels


def test_a_fragment_that_never_stands_alone_is_still_removed():
    """The other half of the same rule: "graph" here is never used on its own."""
    blocks = blocks_from([
        ("Heading", "Knowledge graph"),
        ("Paragraph", "A knowledge graph is a knowledge base. Knowledge graphs store "
                      "entities, and a knowledge graph links them. Many knowledge "
                      "graphs exist, and each knowledge graph differs."),
    ])

    labels = labels_from(blocks, "en")

    assert "graph" not in labels
    assert any("knowledge graph" in label for label in labels)


def test_named_entities_are_found_and_marked():
    """Single-mention entities are what the Wikidata and DBpedia linking consumes.

    Nothing frequency-based can surface them, which is why entity recognition is on
    and why there is a separate scoring signal for it.
    """
    blocks = blocks_from([
        ("Heading", "Knowledge graph"),
        ("Paragraph", "In 2007, both DBpedia and Freebase were founded as graph-based "
                      "knowledge repositories. DBpedia focused on data extracted from "
                      "Wikipedia, while Freebase included public datasets."),
    ])

    result = extract(blocks=blocks, title="Knowledge graph", declared_language="en",
                     requested_language="en", limit=40, min_score=0.0)
    by_label = {t["label"].lower(): t for t in result["terms"]}

    assert "dbpedia" in by_label
    assert by_label["dbpedia"]["isEntity"] is True


def test_people_are_not_extracted_as_vocabulary():
    """PERSON is excluded: people are not vocabulary, and VoX keeps them out of the graph."""
    blocks = blocks_from([
        ("Heading", "Knowledge graph"),
        ("Paragraph", "In 1972, the Austrian linguist Edgar W. Schneider cited the "
                      "presentation. Edgar W. Schneider coined the term knowledge graph "
                      "in his discussion of modular instructional systems."),
    ])

    result = extract(blocks=blocks, title="Knowledge graph", declared_language="en",
                     requested_language="en", limit=40, min_score=0.0)
    entities = [t["label"] for t in result["terms"] if t["isEntity"]]

    assert not any("Schneider" in label for label in entities)


def test_a_romanian_genitive_chain_is_not_cut_in_the_middle():
    """"sistem de gestiune a bazelor de date" is four words joined by two links.

    The run-length cap counted the links, so the phrase was truncated after
    "bazelor" and the term never appeared.
    """
    blocks = blocks_from([
        ("Heading", "Bază de date"),
        ("Paragraph", "Bazele de date sunt manipulate cu ajutorul sistemelor de gestiune "
                      "a bazelor de date. Un sistem de gestiune a bazelor de date "
                      "organizează datele în tabele."),
    ])

    labels = labels_from(blocks, "ro")

    assert any("gestiune a bazelor de date" in label for label in labels)


def test_every_score_part_is_reported_and_the_weights_still_sum_to_one():
    """The explanation is generated from the score parts, so they must all be present."""
    from app.scoring import WEIGHTS

    assert abs(sum(WEIGHTS.values()) - 1.0) < 1e-9

    result = extract(blocks=EN_PAGE, title="Knowledge graph", declared_language="en",
                     requested_language="en", limit=10, min_score=0.0)

    for term in result["terms"]:
        assert set(term["scoreParts"]) == set(WEIGHTS)
        assert 0.0 <= term["score"] <= 1.0
