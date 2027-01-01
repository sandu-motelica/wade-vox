# Testing

What is tested, how to run it, and the latest recorded results. The .NET tests, the dashboard build, `check_routes.py`, `check_queries.py`, `check_extension.py`, `check_error_codes.py`, `e2e_journeys.py`, `recommendation_e2e.py`, `security_probes.py`, `validate_linked_data.py` and `performance.py` were last run on 2 January 2027, and the NLP tests on 1 January 2027; all other results are from 18 December 2026. All runs used one development machine, with all services in Docker.

## Automated tests

| Suite | Command | Result |
|---|---|---|
| Core API | `dotnet test services/core-api/Vox.CoreApi.slnx` | 262 passed |
| Recommendation API | `dotnet test services/recommendation-api/Vox.RecommendationApi.slnx` | 36 passed |
| NLP service | `cd services/nlp && python -m pytest -q` | 57 passed |
| Dashboard | `cd apps/web && npm run build` | Type check and build only; there are no unit tests |

`bash scripts/run-tests.sh` runs both .NET suites, `check_routes.py`, `e2e_journeys.py`, `recommendation_e2e.py`, `validate_linked_data.py` and `security_probes.py`. It starts a separate stack with an empty store on ports 3031, 8091 and 8092, and removes it at the end, so the tests never touch the development data. To run one other script the same way, pass the command: `bash scripts/run-tests.sh python tests/integration/performance.py`.

Without the test store, `dotnet test` skips the tests that need it.

The automated tests do not call Wikidata or DBpedia, because the result would depend on services outside the project. Their answers, errors and outages are tested with stubbed responses. `check_routes.py` does reach them through the API and accepts an outage.

## Integration checks

The scripts are in `tests/integration/`. Run them from the repository root.

| Script | What it checks | Needs the test stack | Result |
|---|---|---|---|
| `check_queries.py` | Every SPARQL query parses and returns its documented row count | No | 33 queries passed |
| `check_extension.py` | Extension manifest, permissions, translations, no inline scripts | No | 27 checks passed |
| `check_error_codes.py` | API error codes match the dashboard translations and the contract | No | 16 checks passed |
| `check_routes.py` | The running Core API answers every operation in its OpenAPI contract, and none crashes | Yes | 39 operations passed |
| `check_production_config.py` | The production configuration does not expose the triple store or the NLP service | Docker Compose only | 21 checks passed |
| `e2e_journeys.py` | Eight user journeys over HTTP, from registration to public sharing | Yes | 95 checks passed |
| `recommendation_e2e.py` | Recommendations change with the profile, feedback and saved terms | Yes | 30 checks passed |
| `validate_linked_data.py` | The export, a public collection and a public concept: the same graph in Turtle, JSON-LD, RDF/XML and N-Triples, valid HTML, RDFa that agrees with the RDF, working links, nothing private | Yes | 48 checks passed |
| `security_probes.py` | Authentication, isolation between users, injection, SSRF, rate limiting | Yes | 90 probes passed |
| `evaluate_extraction.py` | Extraction quality on annotated pages | Yes | See below |
| `performance.py` | Response times and concurrent use | Yes | See below |

`check_queries.py` needs `rdflib`, installed with `pip install pyshacl==0.40.2`. `validate_linked_data.py` also needs `pyRdfa3` and `html5lib`.

The ontology and both seed graphs conform to the SHACL shapes, and both OpenAPI contracts are valid. GitHub Actions runs the automated tests, the SHACL and contract validation, `check_queries.py`, a full Docker Compose start, and `check_routes.py`.

## Extraction quality

Measured on four page excerpts, two in English and two in Romanian, with 133 annotated terms.

| Language | Precision, top 10 | Precision, top 20 | Recall, top 20 | F1, top 20 |
|---|---:|---:|---:|---:|
| All | 0.750 | 0.688 | 0.483 | 0.563 |
| English | 0.750 | 0.775 | 0.467 | 0.582 |
| Romanian | 0.750 | 0.600 | 0.499 | 0.543 |

The set is small and was not annotated independently of the extractor, so these figures only show whether a change makes extraction better or worse. The [annotation guide](../tests/fixtures/evaluation/ANNOTATION-GUIDE.md) gives the details.

## Performance

These are measurements of a development stack, not a benchmark.

| Operation | Median | 95th percentile |
|---|---:|---:|
| List terms (13 concepts) | 34 ms | 52 ms |
| Search terms | 37 ms | 55 ms |
| Knowledge graph | 35 ms | 48 ms |
| Recommendations | 75 ms | 102 ms |
| Public concept page, HTML | 50 ms | 72 ms |
| Public collection page | 51 ms | 80 ms |

- **Reasoning:** a chain of 40 concepts produced 1,599 derived triples in 1.5 seconds.
- **Concurrent reads:** 12 users reading at the same time had a median response of 45 ms, and no user received another user's data.
- **Concurrent writes:** 8 simultaneous writers lost no updates, with a median of 643 ms per write. Each write is validated with SHACL.

Measurement also exposed three slow queries. Opening a public concept took 2.5 seconds with 203 published collections, because the query searched all of them. It now finds the concept's own graph first, which reduced the time to 76 ms. Two other queries combined optional patterns that multiplied each other; rewriting them with `UNION` reduced the export of a 25-concept collection from 5,040 ms to 46 ms.

## Backup and restore

A backup of 120,171 statements in 2,728 named graphs was restored into an empty store and backed up again. Both backups contained the same statements. The scripts are `scripts/backup-rdf.sh` and `scripts/restore-rdf.sh`.

## Not verified yet

- The extension installed in Chrome: follow the [manual test](extension-manual-test.md).
- Layout on a physical phone or tablet. Widths of 390, 768 and 1280 px were checked in browser frames.
- HTML with the W3C validator, and structured data with the Schema Markup Validator. Both need a public address.
- The accuracy of recommendations. There is no reference set of correct recommendations.
