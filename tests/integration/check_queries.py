"""Parse and execute every query in semantic/queries against the seed graph.

This is a pre-flight check that runs without Docker. It proves the queries are
syntactically valid SPARQL 1.1 and that they return the row counts documented in
their headers. The authoritative run is against Fuseki (see the xUnit integration
tests); this script exists so the query library can be checked in isolation.
"""
import sys, pathlib
from rdflib import Graph, URIRef, Literal
from rdflib.plugins.sparql import prepareQuery

ROOT = pathlib.Path(__file__).resolve().parents[2]
ID = "https://example.org/vox/id/"

g = Graph()
g.parse(ROOT / "semantic" / "ontology" / "vox.ttl", format="turtle")
g.parse(ROOT / "semantic" / "seed" / "demo-collection.ttl", format="turtle")

# Expected row counts, from each query's documented header.
EXPECT = {
    "q01-collection-terms.rq":          ({"scheme": URIRef(ID+"web-knowledge"), "lang": Literal("ro")}, 8),
    "q02-concept-sources.rq":           ({"concept": URIRef(ID+"semantic-web")}, 2),
    "q03-unmapped-concepts.rq":         ({"scheme": URIRef(ID+"web-knowledge"), "lang": Literal("en")}, 5),
    "q04-frequent-concepts.rq":         ({"scheme": URIRef(ID+"web-knowledge"), "lang": Literal("en")}, None),
    "q05-semantic-neighbours.rq":       ({"concept": URIRef(ID+"linked-data"), "lang": Literal("en")}, None),
    "q06-co-occurring-concepts.rq":     ({"concept": URIRef(ID+"semantic-web"), "lang": Literal("en")}, 2),
    "q07-recommendation-candidates.rq": ({"user": URIRef(ID+"user-alice"), "lang": Literal("en")}, None),
    "q08-translation-gaps.rq":          ({"scheme": URIRef(ID+"web-knowledge")}, 8),
    "q09-external-provenance.rq":       ({"scheme": URIRef(ID+"web-knowledge")}, 5),
    "q10-export-collection.rq":         ({"scheme": URIRef(ID+"web-knowledge")}, None),
    "q13-search-terms.rq":              ({"scheme": URIRef(ID+"web-knowledge"), "lang": Literal("en"),
                                          "q": Literal(""), "status": Literal("any")}, 8),
    # The seed deliberately holds no accounts: a shipped credential is a backdoor.
    "q12-account-by-identifier.rq":     ({"identifier": Literal("nobody")}, 0),
}

qdir = ROOT / "semantic" / "queries"
files = sorted(qdir.glob("*.rq"))
assert files, "no queries found"

failures = []
for f in files:
    text = f.read_text(encoding="utf-8")
    binds, expected = EXPECT.get(f.name, ({}, None))
    try:
        prepareQuery(text)           # syntax check
        res = g.query(text, initBindings=binds)
        rows = list(res)
        n = len(rows)
        if expected is not None and n != expected:
            failures.append(f"{f.name}: expected {expected} rows, got {n}")
            status = "MISMATCH"
        else:
            status = "ok"
        print(f"{f.name:36s} {status:9s} rows={n}")
    except Exception as e:
        failures.append(f"{f.name}: {type(e).__name__}: {e}")
        print(f"{f.name:36s} ERROR     {type(e).__name__}: {e}")

print()
if failures:
    print("FAILURES:")
    for x in failures:
        print("  -", x)
    sys.exit(1)
print(f"All {len(files)} queries parsed and returned the documented row counts.")
