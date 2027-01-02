# Testing

What is tested, how to run it, and the latest recorded results. All results are from 2 January 2027. Unless a section says otherwise, they come from one development machine with all services in Docker.

## Automated tests

| Suite | Command | Result |
|---|---|---|
| Core API | `dotnet test services/core-api/Vox.CoreApi.slnx` | 269 passed |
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
| `check_queries.py` | Every SPARQL query parses and returns its documented row count | No | 34 queries passed |
| `check_extension.py` | Extension manifest, permissions, translations, no inline scripts | No | 27 checks passed |
| `check_error_codes.py` | API error codes match the dashboard translations and the contract | No | 16 checks passed |
| `check_routes.py` | The running Core API answers every operation in its OpenAPI contract, and none crashes | Yes | 40 operations passed |
| `check_production_config.py` | In the production configuration only the proxy has public ports, every address follows `VOX_DOMAIN`, and `.env.example` names exactly the variables that Compose reads | Docker Compose only | 31 checks passed |
| `e2e_journeys.py` | Eight user journeys over HTTP, from registration to public sharing | Yes | 95 checks passed |
| `recommendation_e2e.py` | Recommendations change with the profile, feedback and saved terms | Yes | 30 checks passed |
| `validate_linked_data.py` | The export, a public collection, a public concept, a taxonomy topic and the ontology at `/vocab`: the same graph in Turtle, JSON-LD, RDF/XML and N-Triples, valid HTML, RDFa that agrees with the RDF, working links, nothing private | Yes | 78 checks passed |
| `security_probes.py` | Authentication, isolation between users, injection, SSRF, rate limiting | Yes | 90 probes passed |
| `evaluate_extraction.py` | Extraction quality on annotated pages | Yes | See below |
| `performance.py` | Response times and concurrent use | Yes | See below |

`check_queries.py` needs `rdflib`, installed with `pip install pyshacl==0.40.2`. `validate_linked_data.py` also needs `pyRdfa3` and `html5lib`.

The ontology and both seed graphs conform to the SHACL shapes, and both OpenAPI contracts are valid. GitHub Actions runs the automated tests, the SHACL and contract validation, `check_queries.py`, a full Docker Compose start, `check_routes.py`, `check_production_config.py`, and `validate_linked_data.py` over HTTPS on the production configuration. The workflow [passed on GitHub](https://github.com/sandu-motelica/wade-vox/actions/runs/53282626208) for commit `ebedad5`.

## HTML validity

The Nu Html Checker, the engine of the W3C validator, reported no errors for a public collection page, a public concept page, `/vocab`, the [technical report](technical-report/index.html) and the [user guide](user-guide/index.html). To check the documents again:

```bash
docker run --rm -v "$PWD/docs:/docs" ghcr.io/validator/validator:latest \
  java -jar /vnu.jar /docs/technical-report/index.html /docs/user-guide/index.html
```

Printed on A4 from Chromium, the report has 28 pages and the guide has 19.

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
| List terms (13 concepts) | 29 ms | 52 ms |
| Search terms | 31 ms | 48 ms |
| Knowledge graph | 23 ms | 40 ms |
| Recommendations | 64 ms | 95 ms |
| Public concept page, HTML | 48 ms | 65 ms |
| Public collection page | 44 ms | 56 ms |

- **Reasoning:** a chain of 40 concepts produced 1,599 derived triples in 0.8 seconds.
- **Concurrent reads:** 12 users reading at the same time had a median response of 53 ms, and no user received another user's data.
- **Concurrent writes:** 8 simultaneous writers lost no updates, with a median of 723 ms per write. Each write is validated with SHACL.

Measurement also exposed three slow queries. Opening a public concept took 2.5 seconds with 203 published collections, because the query searched all of them. It now finds the concept's own graph first, which reduced the time to 76 ms. Two other queries combined optional patterns that multiplied each other; rewriting them with `UNION` reduced the export of a 25-concept collection from 5,040 ms to 46 ms. Long pages were slow for a different reason: the NLP service rebuilt the whole text for every candidate term. Reading it once reduced a page of 60,000 characters from 50.7 to 3.8 seconds, and the extraction quality above did not change.

## Backup and restore

On the production configuration, a backup was restored and backed up again, and both files contained the same statements. A backup of 287,484 statements was restored in 6.5 seconds. The restore refuses to run without `--force` and rejects a damaged file before it changes the store. The scripts are `scripts/backup-rdf.sh` and `scripts/restore-rdf.sh`.

## Production configuration

Tested on a simulated server: an empty Linux container with 2 CPUs, 4 GB of memory and only Docker, with a local domain and a certificate signed by Caddy itself. The only steps were a copy of the repository, three values in `.env` and `docker compose up -d --build`.

| Check | Result |
|---|---|
| First start, with the images built | 134 to 189 seconds; all services healthy, initial data loaded |
| `e2e_journeys.py`, `recommendation_e2e.py`, `validate_linked_data.py` over HTTPS | 95, 30 and 78 checks passed |
| Registration, collection, saved terms, recommendations and public page in a real browser | Worked; the browser contacted only the configured domain |
| Scan of all TCP ports from another container | Of VoX, only 80 and 443 answered |
| Identifiers after the run | None used the development address, in the store or in 20 public representations |
| A graph that breaks a SHACL shape | Rejected with 422 |
| `docker compose down` and `up`, and a restart of the server | Same data and same certificate |
| 700 requests from one client, each with a different forged `X-Forwarded-For` | 600 accepted, 100 refused with 429; other clients unaffected |

Memory use is in the [deployment guide](deployment.md#server-size).

## Deployed server

VoX is deployed at <https://vox-wade.duckdns.org>, on an AWS server with Ubuntu 24.04.

| Check | Result |
|---|---|
| Dashboard, `/health`, `/rec/health` and `/vocab` over HTTPS | 200, trusted certificate |
| The same address over HTTP | Redirects to HTTPS |
| Triple store and NLP service | Reachable; 8,193 triples and 717 public concepts at the first start |
| Identifiers | Use the domain |
| Internal ports | Closed |
| Account, collection, saving terms with the extension, publication and public link, by hand in the browser | Worked |

## Not verified yet

- The full [manual test](extension-manual-test.md) of the extension.
- Layout on a physical phone or tablet. Widths of 390, 768 and 1280 px were checked in browser frames.
- Structured data with the Schema Markup Validator.
- The accuracy of recommendations. There is no reference set of correct recommendations.
