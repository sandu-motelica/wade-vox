"""Validates the RDF export and the published Linked Data over real HTTP.

Builds one collection, publishes it, and reads it back the way another application would:
the owner's export, the public collection and a public concept. The ontology and a topic
of the public taxonomy are read the same way. It checks that:

  1. Turtle, JSON-LD, RDF/XML and N-Triples parse from the bytes sent and hold the same graph.
  2. The public collection holds the whole vocabulary, and nothing that is not in the export.
  3. The HTML pages are valid HTML5, and their RDFa says nothing the RDF does not.
  4. Every link from a public page to another VoX resource resolves on this server.
  5. Nothing private appears in any public representation.
  6. The published ontology is the ontology file, and its page has an anchor for every term.

Usage:
    bash scripts/run-tests.sh python tests/integration/validate_linked_data.py
"""
from __future__ import annotations

import argparse
import io
import re
import sys
import urllib.parse
import urllib.request
import warnings
from pathlib import Path

warnings.filterwarnings("ignore")

import html5lib  # noqa: E402
from pyRdfa import pyRdfa  # noqa: E402
from rdflib import Graph, Literal, URIRef  # noqa: E402
from rdflib.compare import isomorphic  # noqa: E402
from rdflib.namespace import DCTERMS, RDF, SKOS, XSD  # noqa: E402

from e2e_journeys import BASE, ID, account, collection, concept, ok  # noqa: E402

VOX = BASE + "vocab#"
SCHEMA = "https://schema.org/"

# ?format= value, media type, rdflib parser
FORMATS = [
    ("turtle", "text/turtle", "turtle"),
    ("jsonld", "application/ld+json", "json-ld"),
    ("rdfxml", "application/rdf+xml", "xml"),
    ("ntriples", "application/n-triples", "nt"),
]

# Each is something the store holds and publication must not expose.
PRIVATE = [URIRef(VOX + name) for name in (
    "passwordHash", "passwordSalt", "interactionActor", "interactionTarget", "hasPreference",
    "preferredTopic", "preferenceWeight", "denotes", "occursIn", "context", "inGraph",
)] + [DCTERMS.creator, URIRef("http://www.w3.org/ns/prov#wasAttributedTo")]

failures: list[str] = []
checks = 0


def check(condition: bool, description: str, detail: object = "") -> None:
    global checks
    checks += 1
    print(f"  {'ok  ' if condition else 'FAIL'}  {description}")
    if not condition:
        if detail:
            print(f"          {str(detail)[:400]}")
        failures.append(description)


def fetch(url: str, accept: str = "*/*", token: str | None = None) -> tuple[str, bytes]:
    """Returns (media type, body). The body stays bytes: decoding it here would hide a
    document that declares an encoding it is not in."""
    headers = {"Accept": accept}
    if token is not None:
        headers["Authorization"] = f"Bearer {token}"
    with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=30) as response:
        return response.headers.get_content_type(), response.read()


def parse(body: bytes, parser: str) -> Graph:
    """Parses RDF, writing "x"^^xsd:string as "x": one literal in RDF 1.1, two in rdflib."""
    graph = Graph()
    for s, p, o in Graph().parse(data=body, format=parser):
        graph.add((s, p, Literal(str(o)) if getattr(o, "datatype", None) == XSD.string else o))
    return graph


def read_rdf(name: str, url: str, token: str | None = None) -> Graph:
    """Reads every serialization, by ?format= and by Accept, and returns the graph."""
    print(f"\n{name}: RDF")
    reference = Graph()
    for fmt, media_type, parser in FORMATS:
        try:
            sent_as, body = fetch(f"{url}?format={fmt}", token=token)
            graph = parse(body, parser)
            negotiated = parse(fetch(url, media_type, token)[1], parser)
        except Exception as error:
            check(False, f"{fmt} is served and parses", error)
            continue
        reference = reference if len(reference) else graph
        declared = re.match(rb'<\?xml[^>]*encoding="([^"]+)"', body)
        check(sent_as == media_type and (declared is None or declared[1].lower() == b"utf-8"),
              f"{fmt} is sent as {media_type}, in the encoding it declares", (sent_as, body[:60]))
        check(len(graph) > 0 and isomorphic(graph, reference) and isomorphic(graph, negotiated),
              f"{fmt} holds the same graph as the other formats ({len(graph)} triples)")
    return reference


def only_in_page(rdfa: Graph, rdf: Graph) -> list:
    """What a page says and the RDF does not, apart from Schema.org, which only pages use."""
    return [triple for triple in rdfa if triple not in rdf
            and not any(str(term).startswith(SCHEMA) for term in triple[1:])]


def read_page(name: str, core: str, local_name: str, rdf: Graph) -> None:
    print(f"\n{name}: HTML and RDFa")
    subject = URIRef(ID + local_name)
    for lang in ("en", "ro"):
        url = f"{core}/id/{local_name}?lang={lang}"
        media_type, body = fetch(url, "text/html")
        page = body.decode("utf-8")
        try:
            html5lib.HTMLParser(strict=True).parse(io.StringIO(page))
            check(media_type == "text/html", f"[{lang}] the page is valid HTML5")
        except Exception as error:
            check(False, f"[{lang}] the page is valid HTML5", repr(error))

        # Without media_type, pyRdfa reads the page as XML and finds nothing.
        rdfa = pyRdfa(base=url, media_type="text/html").graph_from_source(
            io.BytesIO(body), graph=Graph(), rdfOutput=True)
        check((subject, URIRef(SCHEMA + "name"), None) in rdfa
              and any(str(kind).startswith(SCHEMA) for kind in rdfa.objects(subject, RDF.type)),
              f"[{lang}] its RDFa describes the resource with Schema.org ({len(rdfa)} triples)")
        extra = only_in_page(rdfa, rdf)
        check(not extra, f"[{lang}] its RDFa says nothing that the RDF does not", extra)

        links = set(re.findall(r'<a [^>]*href="([^"]+)"', page))
        check(not any(link.startswith(ID) for link in links),
              f"[{lang}] no link depends on VOX_BASE_URI being this server", links)
        broken = []
        for link in links:
            if link.startswith(("/", "?")):
                try:
                    fetch(urllib.parse.urljoin(url, link), "text/html")
                except Exception as error:
                    broken.append((link, error))
        check(not broken, f"[{lang}] every link to a VoX resource or format resolves", broken)


def read_vocabulary(core: str) -> None:
    source = Path(__file__).resolve().parents[2] / "semantic" / "ontology" / "vox.ttl"
    ontology = Graph().parse(
        data=source.read_text(encoding="utf-8").replace("https://example.org/vox/", BASE),
        format="turtle")
    served = read_rdf("Ontology", f"{core}/vocab")

    print("\nOntology: content and HTML")
    check(isomorphic(served, ontology), "it holds every statement of semantic/ontology/vox.ttl")
    url = f"{core}/vocab"
    page = fetch(url, "text/html")[1]
    try:
        html5lib.HTMLParser(strict=True).parse(io.StringIO(page.decode("utf-8")))
        check(True, "the page is valid HTML5")
    except Exception as error:
        check(False, "the page is valid HTML5", repr(error))
    terms = {str(term) for term in ontology.subjects() if str(term).startswith(VOX)}
    anchors = {VOX + name for name in re.findall(r'<section id="([^"]+)"', page.decode("utf-8"))}
    check(anchors == terms, f"it has an anchor for each of the {len(terms)} terms", anchors ^ terms)
    rdfa = pyRdfa(base=url, media_type="text/html").graph_from_source(
        io.BytesIO(page), graph=Graph(), rdfOutput=True)
    extra = only_in_page(rdfa, served)
    check(len(rdfa) > 0 and not extra,
          f"its RDFa says nothing that the RDF does not ({len(rdfa)} triples)", extra)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--core", default="http://127.0.0.1:8091")
    core = parser.parse_args().core

    # Markup, quotes, a line break and Romanian letters: what each serializer must escape.
    # The definition exists only in English, so the Romanian page has to fall back.
    _, token = account(core, "linked-data")
    cid = collection(core, token, 'Databases <b>& "storage"', "Învățare și cercetare")
    parent = concept(core, token, cid,
                     prefLabels=[{"value": "Database", "language": "en"},
                                 {"value": "Bază de date", "language": "ro"}],
                     definitions=[{"value": 'A "store" & <more>\nsecond line', "language": "en"}])
    child = concept(core, token, cid, prefLabels=[{"value": "Index", "language": "en"}],
                    broaderConceptUris=[ID + parent])
    api = f"{core}/api/v1/collections/{cid}"
    entity = "http://www.wikidata.org/entity/Q8513"
    ok(f"{api}/concepts/{parent}/mappings", token=token, method="POST",
       body={"targetUri": entity, "status": "manual"})
    ok(f"{api}/inferences", token=token, method="POST")
    ok(f"{api}/visibility", token=token, method="PUT", body={"visibility": "public"})

    export = read_rdf("Export", f"{api}/export", token)
    public = read_rdf("Public collection", f"{core}/id/{cid}")
    described = read_rdf("Public concept", f"{core}/id/{parent}")

    print("\nContent")
    parent_iri, child_iri = URIRef(ID + parent), URIRef(ID + child)
    expected = [
        (parent_iri, SKOS.prefLabel, Literal("Bază de date", lang="ro")),
        (parent_iri, SKOS.definition, Literal('A "store" & <more>\nsecond line', lang="en")),
        (child_iri, SKOS.broader, parent_iri),
        (parent_iri, SKOS.narrower, child_iri),
        (parent_iri, SKOS.exactMatch, URIRef(entity)),
    ]
    for name, graph in (("export", export), ("public collection", public)):
        missing = [triple for triple in expected if triple not in graph]
        check(not missing, f"the {name} holds labels, definitions, relations and links", missing)
    extra = [triple for triple in public if triple not in export and triple[1] != SKOS.hasTopConcept]
    check(not extra, "the public collection says nothing that the export does not", extra)
    leaked = [term for term in PRIVATE if (None, term, None) in public + described]
    check(not leaked, "nothing private is in the public RDF", leaked)

    read_page("Public collection", core, cid, public)
    read_page("Public concept", core, parent, described)

    topic = "topic-artificial-intelligence"
    read_page("Taxonomy topic", core, topic, read_rdf("Taxonomy topic", f"{core}/id/{topic}"))
    read_vocabulary(core)

    print()
    if failures:
        print(f"{len(failures)} of {checks} checks FAILED:")
        for failure in failures:
            print(f"  - {failure}")
        sys.exit(1)
    print(f"All {checks} checks passed.")


if __name__ == "__main__":
    main()
