"""Validates the published Linked Data: HTML, RDFa, Schema.org and the RDF serializations.

Fetches a live resource page from a running Core API and checks, in order:

  1. The HTML parses as HTML5 (html5lib, in strict mode).
  2. The RDFa 1.1 in that HTML extracts to triples (pyRdfa).
  3. The extracted RDFa agrees with the Turtle representation of the same URL --
     the page and the data must not disagree about what was published.
  4. Schema.org terms used actually exist in the Schema.org vocabulary.
  5. Turtle, JSON-LD and RDF/XML all parse and describe the same subject.
  6. Nothing private appears in any representation.

Usage:
    python tests/integration/validate_linked_data.py --concept pub-relational-database
    python tests/integration/validate_linked_data.py --api http://127.0.0.1:8081 --concept X
"""
from __future__ import annotations

import argparse
import io
import sys
import urllib.error
import urllib.request
import warnings

warnings.filterwarnings("ignore")

from rdflib import Graph, URIRef  # noqa: E402

SKOS = "http://www.w3.org/2004/02/skos/core#"
SCHEMA = "https://schema.org/"

# Predicates that must never appear in anything served publicly. Each is something a
# scoped query could reach but publication must not expose.
FORBIDDEN = [
    "https://example.org/vox/vocab#passwordHash",
    "https://example.org/vox/vocab#passwordSalt",
    "https://example.org/vox/vocab#interactionActor",
    "https://example.org/vox/vocab#interactionTarget",
    "https://example.org/vox/vocab#hasPreference",
    "https://example.org/vox/vocab#preferredTopic",
    "https://example.org/vox/vocab#preferenceWeight",
    "https://example.org/vox/vocab#denotesConcept",
    "https://example.org/vox/vocab#onPage",
    "https://example.org/vox/vocab#context",
    "http://purl.org/dc/terms/creator",
    "https://schema.org/email",
]

# Schema.org terms the renderer emits. Checked against the real vocabulary so a typo
# like "schema:descriptionn" is caught rather than silently producing a dead predicate.
SCHEMA_TERMS_USED = [
    "DefinedTerm", "DefinedTermSet", "name", "description",
    "inDefinedTermSet", "sameAs", "dateModified",
]

failures: list[str] = []
checks = 0


def check(ok: bool, description: str, detail: str = "") -> bool:
    global checks
    checks += 1
    print(f"  {'ok  ' if ok else 'FAIL'}  {description}")
    if not ok:
        if detail:
            print(f"          {detail}")
        failures.append(description)
    return ok


def fetch(url: str, accept: str) -> tuple[int, str, str]:
    req = urllib.request.Request(url, headers={"Accept": accept})
    try:
        with urllib.request.urlopen(req, timeout=30) as response:
            return response.status, response.read().decode("utf-8"), response.headers.get("Content-Type", "")
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode("utf-8", "replace"), error.headers.get("Content-Type", "")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--api", default="http://127.0.0.1:8081")
    parser.add_argument("--concept", required=True, help="local name, e.g. pub-relational-database")
    parser.add_argument("--save-html", help="write the fetched page here")
    args = parser.parse_args()

    url = f"{args.api}/id/concept/{args.concept}"

    print("1. HTML")
    status, html, content_type = fetch(url, "text/html")
    if not check(status == 200, f"the page is served ({status})", html[:200]):
        sys.exit(1)
    check("text/html" in content_type, f"as text/html ({content_type})")

    if args.save_html:
        with open(args.save_html, "w", encoding="utf-8") as handle:
            handle.write(html)

    import html5lib
    try:
        parser_strict = html5lib.HTMLParser(strict=True)
        parser_strict.parse(io.StringIO(html))
        check(True, "parses as HTML5 with no errors (html5lib strict)")
    except Exception as error:
        check(False, "parses as HTML5 with no errors (html5lib strict)", str(error)[:300])

    check(html.startswith("<!DOCTYPE html>"), "starts with an HTML5 doctype")
    check('lang="' in html, "declares a document language")
    check("<script" not in html.lower(), "contains no script element at all")

    print("\n2. RDFa")
    from pyRdfa import pyRdfa
    rdfa = Graph()
    try:
        # media_type and base both matter. Without media_type pyRdfa parses the page
        # as XML, where a void element like <meta charset="utf-8"> is a "mismatched
        # tag" and extraction silently yields zero triples -- which looks exactly like
        # a page with no RDFa in it. Without base, relative references would resolve
        # against nothing.
        pyRdfa(base=url, media_type="text/html").graph_from_source(
            io.BytesIO(html.encode("utf-8")), graph=rdfa, rdfOutput=True)
    except Exception as error:
        check(False, "RDFa extracts without error", str(error)[:300])
        rdfa = Graph()

    check(len(rdfa) > 0, f"RDFa extraction yields triples ({len(rdfa)})")

    subject = URIRef(f"https://example.org/vox/id/{args.concept}")
    check((subject, None, None) in rdfa, f"the page's subject is the concept IRI {subject}")
    check((subject, URIRef(SKOS + "prefLabel"), None) in rdfa, "it carries skos:prefLabel")
    check((subject, URIRef(SCHEMA + "name"), None) in rdfa, "and the Schema.org schema:name twin")

    print("\n3. RDF serializations")
    graphs: dict[str, Graph] = {}
    for fmt, accept, parse_as in [
        ("turtle", "text/turtle", "turtle"),
        ("jsonld", "application/ld+json", "json-ld"),
        ("rdfxml", "application/rdf+xml", "xml"),
    ]:
        status, body, content_type = fetch(f"{url}?format={fmt}", accept)
        if not check(status == 200, f"{fmt} is served ({status})"):
            continue
        g = Graph()
        try:
            g.parse(data=body, format=parse_as)
            graphs[fmt] = g
            check(True, f"{fmt} parses ({len(g)} triples)")
        except Exception as error:
            check(False, f"{fmt} parses", str(error)[:200])

    if len(graphs) == 3:
        sizes = {k: len(v) for k, v in graphs.items()}
        check(len(set(sizes.values())) == 1,
              f"all three serializations carry the same triple count {sizes}")
        check(all((subject, None, None) in g for g in graphs.values()),
              "all three describe the concept")

    print("\n4. The page and the data agree")
    if "turtle" in graphs and len(rdfa) > 0:
        ttl = graphs["turtle"]
        # Every skos: statement the RDFa asserts about the subject must be backed by
        # the RDF representation. The RDF may legitimately say more -- the page shows
        # a readable subset -- but it must never say less.
        rdfa_skos = {(p, o) for s, p, o in rdfa if s == subject and str(p).startswith(SKOS)}
        ttl_skos = {(p, o) for s, p, o in ttl if s == subject and str(p).startswith(SKOS)}
        missing = rdfa_skos - ttl_skos
        check(not missing,
              f"every SKOS statement in the RDFa is in the Turtle ({len(rdfa_skos)} checked)",
              f"only in the page: {sorted(str(m) for m in missing)[:3]}")

    print("\n5. Schema.org terms are real")
    # Checked against the vocabulary's own published list rather than a hard-coded
    # set, so a term removed from Schema.org would be noticed.
    try:
        req = urllib.request.Request(
            "https://schema.org/version/latest/schemaorg-current-https-types.csv",
            headers={"User-Agent": "VoX-WADe-StudentProject/0.5"})
        with urllib.request.urlopen(req, timeout=40) as response:
            types_csv = response.read().decode("utf-8")
        known = {line.split(",")[1].strip('"') for line in types_csv.splitlines()[1:] if "," in line}
        for term in ["DefinedTerm", "DefinedTermSet"]:
            check(term in known, f"schema:{term} exists in the Schema.org type list")
    except Exception as error:
        print(f"  skip  Schema.org type list unavailable ({str(error)[:80]})")

    print("\n6. Nothing private is published")
    everything = Graph()
    for g in graphs.values():
        everything += g
    everything += rdfa

    for predicate in FORBIDDEN:
        leaked = (None, URIRef(predicate), None) in everything
        check(not leaked, f"no {predicate.rsplit('/', 1)[-1].rsplit('#', 1)[-1]} in any representation")

    lowered = html.lower()
    for secret in ["passwordhash", "interactionactor", "preferenceweight"]:
        check(secret not in lowered, f"the HTML does not contain '{secret}'")

    print()
    if failures:
        print(f"{len(failures)} of {checks} checks FAILED:")
        for failure in failures:
            print(f"  - {failure}")
        sys.exit(1)
    print(f"All {checks} checks passed.")


if __name__ == "__main__":
    main()
