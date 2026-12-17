# P1 spike: RDF storage and SPARQL

**Date:** 2026-12-17
**Gate for this phase:** RDF is genuinely written and read back, and survives a
restart. Both are demonstrated below.

## Choice of triple store image

The plan proposed Apache Jena Fuseki with TDB2. Two community images were evaluated:

| Image | Finding | Decision |
|---|---|---|
| `stain/jena-fuseki` | Last updated 2024-07-31 | Rejected: stale |
| `secoresearch/fuseki:6.3.0` | Actively maintained (2026-11-24), but ships **TDB1**, a Lucene text index and a third-party `SilkFunctions` class, with the dataset fixed as `ds` | Rejected: not what the report would be describing |
| **Built from the official Apache distribution** | Jena Fuseki 6.1.0, SHA-512 verified against the checksum Apache publishes | **Chosen** |

`infra/fuseki/Dockerfile` downloads `apache-jena-fuseki-6.1.0.tar.gz` from
`archive.apache.org` and verifies it against the published SHA-512 before unpacking.
The container runs as a non-root user. The result is that the version named in the
technical report is exactly the version that runs, and no unreviewed third-party code
is in the container.

Confirmed at runtime:

```
$ curl -s http://127.0.0.1:3030/$/server
version: 6.1.0
dataset: /vox | services: data, query, shacl, update
```

## Named graphs: a finding that changed the design

The dataset is configured with `tdb2:unionDefaultGraph true`, so the queryable default
graph is the union of all named graphs. The consequence, discovered by measurement:

**Triples written to the real default graph are invisible to queries.** Loading the
seed into `?default` reported HTTP 200 and then `SELECT (COUNT(*))` returned 181 — the
ontology only, not the 206 seed triples.

Loading the same file into a named graph gave the expected result:

```
g                                                              n
https://example.org/vox/graph/collection/web-knowledge         206
https://example.org/vox/graph/ontology                         181
                                                        total: 387
```

So **everything in VoX goes into a named graph.** This is not merely a workaround: one
named graph per collection is also the authorization boundary, so a query is scoped to
the graphs a caller may read rather than filtering rows afterwards. It is recorded in
`scripts/load-semantic-assets.sh` so it is not rediscovered later.

## Persistence gate

The container was **destroyed and recreated**, not merely restarted, so that the test
exercises the volume rather than the process:

```
before:                    387 triples
docker compose stop fuseki
docker compose rm -f fuseki     <- container removed
docker compose up -d fuseki     <- new container
after:                     387 triples

Romanian literal survived: "Graf de cunoștințe"
```

**Gate passed.** RDF is persistent storage, not an export format.

## SPARQL

Ten queries live in `semantic/queries/`, each with a documented purpose, its
parameters, and the result expected on the seed data. They are executed by the
application through `SparqlQueryLibrary`; they are files rather than C# string
constants so the artefact that is reviewed, run and cited in the report is the same
artefact.

All ten were verified twice: against an in-memory rdflib graph
(`tests/integration/check_queries.py`) and against the live Fuseki instance
(`RdfStoreIntegrationTests.Every_query_in_the_library_executes_against_the_store`).

```
q01-collection-terms                 ok  rows=8
q02-concept-sources                  ok  rows=2
q03-unmapped-concepts                ok  rows=5
q04-frequent-concepts                ok  rows=4
q05-semantic-neighbours              ok  rows=3
q06-co-occurring-concepts            ok  rows=2
q07-recommendation-candidates        ok  rows=3
q08-translation-gaps                 ok  rows=8
q09-external-provenance              ok  rows=5
q10-export-collection                ok  rows=92
All 10 queries parsed and returned the documented row counts.
```

Features these queries already drive, rather than demonstrate in isolation:
`q01` labels the Collections screen with language fallback, `q03` is the review queue,
`q08` is the internationalization panel, `q09` is the provenance view, and `q10` is the
export endpoint. SPARQL 1.1 property paths are used in `q05` for transitive ancestors.

### Writing a query that returns one row per concept

`q03` first returned 9 rows for 5 concepts, because `GROUP BY ?concept ?label` with
multilingual labels yields one row per label. It was fixed by resolving the label in a
requested language with a fallback, the same pattern as `q01`. This is the kind of
defect that a row-count assertion catches and an eyeball does not, which is why every
query file documents its expected result.

## SHACL

`semantic/shapes/vox-shapes.ttl` is enforced before every write. A graph that does not
conform is never persisted, and the validation report is translated into a 422 with
the specific constraint and focus node.

The shapes were validated with **three independent implementations**, which agree:

| Implementation | Valid seed | Invalid fixture |
|---|---|---|
| pySHACL 0.40.2 | conforms | 9 violations |
| Apache Jena (Fuseki `/vox/shacl`) | conforms | same 9 violations |
| dotNetRDF 3.5.2 (the write path) | conforms | detected, write refused |

The invalid fixture (`tests/fixtures/rdf/invalid-concept.ttl`) plants eight distinct
violations on purpose: duplicate prefLabel per language, concept with no scheme,
untagged label, score out of range, string instead of an IRI target, automatic mapping
with no score, occurrence with no provenance, and an email address smuggled into the
graph. All eight are caught.

## Versions pinned

| Component | Version | How it was checked |
|---|---|---|
| Apache Jena Fuseki | 6.1.0 | `/$/server` on the running container |
| dotNetRDF | 3.5.2 | NuGet flat container index |
| AngleSharp | 1.11.1 | NuGet flat container index |
| .NET | 10.0 | `dotnet --version` → 10.0.400 |
| pySHACL | 0.40.2 | PyPI |
| rdflib | 7.6.0 | resolved by pySHACL |
| spaCy | 3.8.21, models `en_core_web_sm` / `ro_core_news_sm` 3.8.0 | PyPI and the spacy-models releases |

Romanian spaCy models exist at the matching version, so the multilingual pipeline
planned for P2 is feasible. This was checked, not assumed.
