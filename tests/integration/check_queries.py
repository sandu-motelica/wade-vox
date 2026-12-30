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

# The public taxonomy is checked in a graph of its own rather than merged into the
# one above. Merging it would quietly change the row counts every other query in
# this file documents, and a check whose expectations drift with unrelated data
# stops being a check.
pub = Graph()
pub.parse(ROOT / "semantic" / "seed" / "public-taxonomy.ttl", format="turtle")

# Queries evaluated against the public taxonomy alone, which in the service is part
# of every caller's read scope.
#
# The pool holds 54 concepts with a real hierarchy.
# These are the counts over the taxonomy *file*, with no entailments materialized. The
# running store holds more -- the Core API materializes SKOS entailments into the
# public graph at startup, giving 118 neighbour features where the file has 59. That
# difference is the reasoning doing its job, and it is measured against the live store
# rather than here, where there is no reasoner.
#
# Each entry is (bindings, expected rows).
PUBLIC_POOL = {
    "q14-candidate-concepts.rq": ({}, 54),
    "q15-concept-features.rq":   ({}, 167),
    "q21-topic-catalogue.rq":    ({"lang": Literal("en")}, 5),
}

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
    "q16-user-preferences.rq":          ({"person": URIRef(ID+"user-alice")}, 2),
    "q17-user-interactions.rq":         ({"person": URIRef(ID+"user-alice")}, 2),
    # q18 runs against the catalog, which the seed does not ship -- publishing a
    # fixture would put a demo collection on the open web the moment a stack starts.
    "q18-public-collections.rq":        ({}, 0),
    "q19-public-resource.rq":           ({"concept": URIRef(ID+"semantic-web"),
                                          "lang": Literal("en")}, 1),
    "q20-concept-graph.rq":             ({"concept": URIRef(ID+"semantic-web"),
                                          "lang": Literal("en")}, 3),
    # A CONSTRUCT: the count is triples produced, not solution rows.
    "q22-public-concept-description.rq": ({"concept": URIRef(ID+"semantic-web")}, 20),
    # q23 always answers, even on a collection reasoning has never touched: the
    # aggregate groups on two optional timestamps, so an unreasoned collection gets one
    # row with both unbound rather than no row at all. That property is the point of
    # the query -- "never run" and "run and produced nothing" are different answers --
    # so the expectation is the row, not a count of inferences.
    "q23-inference-status.rq":          ({"collection": URIRef(ID+"web-knowledge")}, 1),
    # Another CONSTRUCT, counted in triples.
    "q24-public-collection-description.rq": ({"collection": URIRef(ID+"web-knowledge")}, 45),
    # The scope-narrowing lookup. One row by construction -- it carries LIMIT 1 -- so
    # the expectation is that a published concept resolves to a scheme at all.
    "q25-published-concept-scheme.rq":  ({"concept": URIRef(ID+"semantic-web")}, 1),
    # q26 takes no parameters: it returns every title in whatever scope it is given,
    # and the caller keys them by collection. Against the demo collection that is the
    # one scheme it defines, one row per language.
    "q26-owned-collection-titles.rq":   ({}, 2),
    "q29-rejected-targets.rq":          ({"concept": URIRef(ID+"knowledge-graph")}, 1),
}

qdir = ROOT / "semantic" / "queries"
files = sorted(qdir.glob("*.rq"))
assert files, "no queries found"

failures = []
for f in files:
    text = f.read_text(encoding="utf-8")
    if f.name in PUBLIC_POOL:
        (binds, expected), dataset = PUBLIC_POOL[f.name], pub
    else:
        binds, expected = EXPECT.get(f.name, ({}, None))
        dataset = g
    try:
        prepareQuery(text)           # syntax check
        res = dataset.query(text, initBindings=binds)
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
