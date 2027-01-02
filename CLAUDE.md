# CLAUDE.md: VoX (Web Vocabulary Extractor)

Guidance for AI-assisted development in this repository.

## Project

VoX extracts multilingual vocabularies from HTML pages, links each term to a knowledge model, stores everything as RDF and publishes chosen collections as Linked Data. The domain is **Learning & Research**; the languages are English and Romanian.

It is a two-person project for the Web Application Development (WADe) course, UAIC. The course is primarily about the Semantic Web, knowledge modeling and interoperability, so RDF, SPARQL, vocabulary reuse and Linked Data are the core of the solution, not an export layer.

## Sources of truth

| Question | Source |
|---|---|
| What is required? | `docs/requirements/professor-requirements.md`, `docs/requirements/vox-project-requirements.md` (IDs PR, D, VX) |
| What is done, and what is left? | `docs/requirements.md` (public status, IDs V and G), `docs/testing.md` (results), `docs/requirements/project-checklist.md` (IDs PR, D, VX) |
| How does it work? | The code, then `docs/architecture/`, `contracts/`, `semantic/` |
| Semantic Web background | `docs/knowledge/` (table below) |
| Original course PDFs | `resources/`, only when the knowledge files are insufficient or need verification |
| Original plan and intent | `VoX_Implementation_Plan.md` (Romanian). A proposal, not a specification: where it differs from the code, the code is current |

- All requirements are mandatory; only bonuses are optional, and they count only once everything is met and deployed. Treat the requirements as settled and do not reopen their wording.
- Stack choices, numeric targets and passages marked "VoX guidance", "VoX recommendation" or "proposed" are not requirements.
- Local-only, possibly missing from a clone: `docs/requirements/`, `docs/knowledge/`, `resources/`, `VoX_Implementation_Plan.md`, and the older `docs/requirements-matrix.md` and `docs/test-evidence/`, which are kept as history and no longer updated. Without them, use `docs/requirements.md` and the official course pages it links to.

| Task | Read in `docs/knowledge/` |
|---|---|
| Concepts, terms, annotation | `01-knowledge-modeling.md` |
| RDF modeling, IRIs, provenance | `02-rdf-data-model.md` |
| Taxonomies, SKOS, mappings | `03-rdfs-and-skos.md` |
| Queries and RDF storage | `04-sparql.md` |
| URI design, publishing | `05-linked-data.md` |
| Schema.org, RDFa, structured HTML | `06-schema-org-and-rdfa.md` |
| External entity linking | `07-wikidata-and-dbpedia.md` |
| Languages, term extraction | `08-multilingual-vocabularies.md` |
| Recommendations | `09-recommendation-systems.md` |
| Ontologies, reasoning (bonus) | `10-owl-and-reasoning.md` |
| SHACL (bonus) | `11-shacl-validation.md` |
| Services, API design, OpenAPI | `12-rest-and-openapi.md` |

## Current state

The services, dashboard and extension are implemented and deployed on an AWS server at <https://vox-wade.duckdns.org>. The technical report and user guide are Scholarly HTML in `docs/technical-report/` and `docs/user-guide/`, the wiki sources are in `docs/wiki/`. **The video is not done and the wiki is not published.** Read `docs/deployment.md` before changing anything that runs in production.

| Component | Path | Stack |
|---|---|---|
| Core API | `services/core-api/` | ASP.NET Core 10, dotNetRDF, AngleSharp |
| Recommendation API | `services/recommendation-api/` | ASP.NET Core 10, read-only SPARQL |
| NLP service | `services/nlp/` | Python 3.12, FastAPI, spaCy (EN and RO models); internal only |
| Triple store | `infra/fuseki/` | Apache Jena Fuseki 6.1.0, TDB2 |
| Dashboard | `apps/web/` | React 19, TypeScript, Vite; in production built into the `web` image |
| Reverse proxy | `infra/caddy/` | Caddy; production only, the one service with public ports |
| Browser extension | `apps/extension/` | Chrome Manifest V3, plain JavaScript, no build tooling |
| Semantic assets | `semantic/` | Ontology, SHACL shapes, SPARQL queries, inference rules, seed data |

## Architecture rules

- RDF is the source of truth for all domain data. No SQL store.
- The Core API is the only service that writes to the triple store. The recommendation service has only the query endpoint, and the NLP service never sees the store. (The `semantic-loader` container, which runs `scripts/load-semantic-assets.sh` at every start, and the restore script write directly.)
- SPARQL drives product features. Queries live in `semantic/queries/` and rules in `semantic/rules/`, not inline in controllers.
- Every graph is validated with SHACL before it is written.
- Each collection has its own named graph, which is also the authorization boundary. Never query the union default graph on a user's behalf.
- Reasoning runs per collection graph, never dataset-wide, and inferred triples stay distinguishable from asserted ones.
- An external match is a candidate until a user confirms it. SKOS mapping relations are written only for confirmed or manual mappings; terms without a match stay valid and unmapped.
- Recommendations stay in a separate, independently deployable service. Clients call it directly.
- Reuse SKOS, Schema.org, Dublin Core and PROV-O. Add a `vox:` term only when no standard term fits.
- Identifiers are opaque and permanent (`docs/architecture/uri-policy.md`).
- Files in `semantic/` always use `https://example.org/vox/`; the configured base replaces it when they are read. Load a new Turtle file through `VoxVocabulary.LoadTurtle` or the load script, never directly.
- Treat captured HTML as untrusted: parse inert, never execute, sanitize on output.

## Working rules

- Work on one agreed task at a time and do not start the next without explicit approval. Ask before changing architecture, domain or mandatory scope.
- For each task: implement, test, run the tests, update `docs/requirements.md`, `docs/testing.md` and the checklist, and report DONE / PARTIAL / NOT DONE.
- A requirement is DONE only with a referenced test, recorded output or reachable URL. Implemented without evidence is PARTIAL.
- Keep the OpenAPI contracts in step with the routes; `ContractTests` compares them in both directions.
- User-visible text needs both English and Romanian. API errors use stable codes that the clients translate.
- Keep diffs small and follow existing local patterns. No Kubernetes, no message broker, no abstraction without a second caller.
- Never fabricate external entities (QIDs, DBpedia URIs), measurements, test results, commit history or contributions. Members write their own contribution statements.
- Verify library versions and public endpoint behavior against official documentation.
- Never commit secrets. `.env` is ignored; `.env.example` holds placeholders only.
- Write documentation in English. Do not edit `docs/knowledge/` unless asked.
- Local-only files are listed in `.git/info/exclude`, not in `.gitignore`. Never force-add them. If a new file does not appear in `git status`, check it with `git check-ignore -v <path>`.
- Keep public documentation short and written for readers of the project. No progress logs or session notes. Do not put plan stage numbers in code, documentation or commit messages.

## Commands

```bash
cp .env.example .env                            # then set VOX_AUTH_SIGNING_KEY
docker compose up -d                            # also loads the ontology, demo seed, public taxonomy
(cd apps/web && npm install && npm run dev)     # dashboard on http://127.0.0.1:5173
bash scripts/build-extension.sh                 # then load dist/extension unpacked

bash scripts/run-tests.sh                       # .NET and stack tests on a throwaway stack
dotnet test services/core-api/Vox.CoreApi.slnx  # store-backed tests skip without the test store
dotnet test services/recommendation-api/Vox.RecommendationApi.slnx
(cd services/nlp && python -m pytest -q)
(cd apps/web && npm run build)                  # type check and build; no unit tests
```

Host ports from `.env.example`: Core API 8081, Recommendation API 8082, Fuseki 3030 (development only).

Checks in `tests/integration/`:

- **No running stack needed:** `check_queries.py`, `check_extension.py`, `check_error_codes.py`, `check_production_config.py` (needs Docker)
- **Test stack needed** (`scripts/run-tests.sh [command]`, never the development stack): `check_routes.py`, `e2e_journeys.py`, `security_probes.py`, `validate_linked_data.py`, `recommendation_e2e.py`, `performance.py`
