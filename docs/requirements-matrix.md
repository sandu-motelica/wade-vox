# VoX — Requirements traceability matrix

**Status vocabulary**
- `DONE` — implemented **and** backed by referenced evidence (a test that runs, a recorded command output, or a reachable URL).
- `PARTIAL` — implemented in part, or implemented without sufficient evidence.
- `NOT DONE` — not started.

**Last updated:** 2026-12-17 (end of P1)
**Phases completed:** P0, P1

Evidence paths are relative to the repository root. Recorded command transcripts live
in `docs/test-evidence/`.

---

## A. Requirements taken from the official project proposal (V01–V06)

Source: <https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/projects/index.html>, proposal 5 (VoX), verified 2026-12-17.

| ID | Official requirement (paraphrased) | Implementation | Status | Evidence |
|---|---|---|---|---|
| V01 | Web-browser tool, for instance a browser extension | Chromium Manifest V3 extension (`apps/extension/`) | NOT DONE | Planned P2 |
| V02 | Extracts vocabulary from an HTML document | AngleSharp HTML parsing + spaCy NLP over extracted text | NOT DONE | Planned P2 |
| V03 | Vocabularies are multilingual | SKOS language-tagged labels (EN/RO), at most one `skos:prefLabel` per language enforced by SHACL; label resolution with explicit fallback | PARTIAL | `q02` returns the same concept denoted in EN and RO (`docs/test-evidence/P1-integration-run.md` §4); diacritics round-trip through write and read (test `Romanian_diacritics_survive_a_write_and_read_round_trip`, evidence §5); `q08` reports coverage gaps. Extraction from real pages is P2 |
| V04 | Each term is associated with a knowledge model: taxonomy, schema.org, DBpedia and/or Wikidata | `vox:ConceptMapping` with target IRI, source, method, score, status, explanation and provenance; SKOS relation materialised only on confirmation | PARTIAL | Live lookup via `GET /api/v1/candidates` returns verified Wikidata entities with scores and explanations (`docs/spike/P1-external-sources.md`); `q09` shows the provenance trail (evidence §4). **No endpoint yet for a user to confirm or reject** — that is P3 |
| V05 | At least one prototype application focused on a specific domain | Domain: Learning & Research | PARTIAL | Domain fixed in `VoX_Implementation_Plan.md` §1; seed data is a research-domain concept scheme |
| V06 | Internationalization aspects taken into consideration | Language tags throughout RDF, explicit fallback rather than silent substitution, closed language list validated before query time, Unicode preserved | PARTIAL | `q01` returns `usedFallback` per row (evidence §4); unsupported tag returns 400, not an empty result (evidence §7); UI i18n is P2+ |

## B. Requirements taken from the official requirements & deliverables page (G01–G11)

Source: <https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/web-projects.html>, verified 2026-12-17.

| ID | Official requirement (paraphrased) | Implementation | Status | Evidence |
|---|---|---|---|---|
| G01 | (Micro-)service-based web application | Core API, NLP service, Recommendation service and Fuseki as separate containers on an internal network | PARTIAL | `docker-compose.yml` (Core API + Fuseki run and are healthy); `docs/architecture/c4-container.md`. NLP and recommendation services are P2 and P4 |
| G02 | Mandatory micro-service giving content-based recommendations using tags, user profile and user behaviour | Dedicated `services/recommendation-api`, read-only SPARQL access | NOT DONE | Planned P4 |
| G03 | All data managed by the application described in RDF, based on existing knowledge models | Fuseki/TDB2 is the only domain store, no SQL anywhere; SKOS, Schema.org, Dublin Core Terms and PROV-O reused, own `vox:` vocabulary only where no standard term exists | DONE (for the data that exists today) | Persistence gate: 414 triples survived container **destruction and recreation** (`docs/test-evidence/P1-integration-run.md` §8); write path in `VocabularyWriteService`; `docs/spike/P1-rdf-store.md` |
| G04 | Queries must use SPARQL | Ten versioned, parameterized queries in files, executed by the Core API; property paths, aggregation and CONSTRUCT all used | DONE (for the features that exist today) | Every read endpoint is served by a query file; all ten execute against Fuseki (`Every_query_in_the_library_executes_against_the_store`) and against rdflib (`tests/integration/check_queries.py`); evidence §4 and §9 |
| G05 | Valid HTML output plus schema.org and RDFa constructs | Server-rendered public resource pages | NOT DONE | Planned P5 |
| G06 | Each resource of interest exposed and shared via generated URL and/or QR code | Opaque, stable URIs under a configurable `VOX_BASE_URI`; export in four serializations | PARTIAL | `docs/architecture/uri-policy.md`, `VoxUri`; export endpoint works. Content negotiation on `/id/{type}/{id}` and QR are P5 |
| G07 | REST and/or GraphQL API, documented with OpenAPI, with usage examples | REST + OpenAPI contract in `contracts/openapi.yaml` | PARTIAL | `contracts/openapi.yaml` covers P1 endpoints only |
| G08 | Web engineering practice: documentation, TDD, modularity, bug reporting, source control | xUnit + Python checks + GitHub Actions CI in three jobs (semantic assets, Core API with a real triple store, compose build and persistence gate) | PARTIAL | `.github/workflows/ci.yml`; 50 tests. Wiki and issue tracking not yet published |
| G09 | Open-source code licence and Creative Commons content terms | MIT for code, CC BY 4.0 for project-originated data, third-party licences recorded | DONE | `LICENSE`, `DATA-LICENSE.md`, `THIRD-PARTY-NOTICES.md` |
| G10 | Fully implemented and deployed solution | VPS + Docker Compose + HTTPS reverse proxy | NOT DONE | Planned P7 |
| G11 | Team work: 2 members, each stating their most important contributions | Wiki page "Team Contributions" | NOT DONE | Planned; must be written by the members themselves, not generated |

## C. Bonus criteria (official list, maximum 3 points in total per team)

Bonuses are granted only if the solution fully complies with all requirements and is operational.

| Bonus | Planned? | Status | Evidence |
|---|---|---|---|
| SHACL validation of RDF data | Yes | PARTIAL | Shapes enforced before every write; an invalid payload returns 422 and stores nothing (evidence §6). Agreed by **three independent implementations** — pySHACL, Apache Jena and dotNetRDF (evidence §9). Bonus is only claimable once the whole project is complete and deployed |
| Decentralized approach based on Solid | No — out of scope for this delivery | NOT DONE | — |
| Deep/machine learning and/or blockchain | Partially (pretrained NLP models only; no claim of novel ML) | NOT DONE | Planned P2 |
| User interaction / experience methods | Yes | NOT DONE | Planned P3+ |
| Description Logics reasoning and/or rule-based reasoning | Yes (rule-based, Jena) | NOT DONE | Planned P5 |
| Interoperability, performance and/or security aspects | Yes | PARTIAL | Four serializations round-trip without triple loss (`An_exported_collection_round_trips_through_every_serialization`); SPARQL injection tested with hostile input (`SparqlInjectionTests`, 8 tests); personal data refused by SHACL. Threat model and measurements are P6 |

## D. Deliverables (all mandatory per the official page)

| # | Deliverable | Status | Evidence |
|---|---|---|---|
| 1 | Public wiki, English, tagged `project` `infoiasi` `wade` `web`, linking every deliverable | NOT DONE | Planned P8; progress notes drafted in `docs/` from P0 |
| 2 | Architecture documentation (SOA + software design, diagrams, I/O formats, flows) | PARTIAL | `docs/architecture/c4-context.md`, `c4-container.md`, `uri-policy.md`. Component and sequence diagrams pending |
| 3 | OpenAPI specification with usage examples and case studies | PARTIAL | `contracts/openapi.yaml` — valid OpenAPI 3.1, 9 paths, 14 schemas, request/response examples including the rejection cases. Covers only the endpoints that exist; the rest are added as they are built |
| 4 | Technical report, Scholarly HTML, min. 10 printed A4 pages; user guide (Scholarly HTML, screenshots, ≥3 case studies); (U)HD video demo 5–7 min | NOT DONE | Planned P8 |
| 5 | Fully implemented and deployed solution | NOT DONE | Planned P7 |

## E. Open questions to confirm with the teammate and/or the lecturer

1. Any additional requirement stated in labs 1–7 that is not on the public pages.
2. Whether the project registration (form closed 2 November 2026) recorded both members and the VoX proposal.
3. Confirmation of the presentation slot (week #14) and of the submission channel.

---

## F. Phase P1 summary

**Status at the end of P1 (2026-12-17).** Counts are over V01–V06 and G01–G11.

| Status | Count | Requirements |
|---|---|---|
| DONE | 3 | G03, G04, G09 |
| PARTIAL | 8 | V03, V04, V05, V06, G01, G06, G07, G08 |
| NOT DONE | 6 | V01, V02, G02, G05, G10, G11 |
| **Total** | **17** | V01–V06 and G01–G11 |

`DONE` on G03 and G04 means *for the data and features that exist today*. They will be
re-verified at every later phase, because a new feature can introduce a non-RDF store
or a hand-rolled query, and the claim must keep being true rather than having been
true once.

### The P1 gate

> *Gate: RDF written and read back, for real.*

**Passed.** 414 triples, including Romanian language-tagged literals, survived the
destruction and recreation of the triple-store container. Recorded in
`docs/test-evidence/P1-integration-run.md` §8.

### Decisions taken during P1 that differ from the plan

1. **The Fuseki image is built from the official Apache distribution** rather than
   taken from Docker Hub. Both maintained community images were unsuitable: one is
   stale since 2024, the other ships TDB1 plus third-party code and a fixed dataset
   name. Reasons in `docs/spike/P1-rdf-store.md`.
2. **Everything is stored in named graphs.** With `tdb2:unionDefaultGraph`, triples
   written to the real default graph are invisible to queries — measured, not assumed.
   One named graph per collection doubles as the authorization boundary.
3. **DBpedia Lookup is not used.** It did not respond at all during the spike; the
   SPARQL endpoint is used instead. `docs/spike/P1-external-sources.md`.
4. **The query library has ten queries, not the three the P1 plan asked for.** Writing
   them early fixed the shape of the model before any UI depended on it, and `q07`
   already encodes what the recommendation service will need in P4.

### Defects found and fixed during P1

Recorded because the plan asks for unresolved failures to be reported, and these were
genuine bugs rather than typos:

| Defect | Consequence if unfixed | Fix |
|---|---|---|
| `q03` grouped by label, returning one row per language | The review queue would list every concept twice | Resolve the label in a requested language with fallback |
| The DBpedia query filtered `LCASE(STR(?label))` over an unbound `?label` | A full scan of every label in DBpedia; never completed, and looked exactly like an outage | Bind `?label` through `VALUES` with a bounded set of case variants |
| `SetVariable` was used with `@token` placeholders | The placeholder would never bind; the query would reach the endpoint malformed | Use `?name` SPARQL variables consistently; a test now pins the convention |
| dotNetRDF set an exported graph's base to the Fuseki endpoint | `http://127.0.0.1:3030/vox/query` published inside every exported RDF file | Set the base to the configured public namespace |
| SHACL messages were rendered with their language tag | Users would see `...@en` appended to every error | Read the literal's value rather than its string form |
| The SHACL score constraint contradicted the manual-mapping exemption | Every manual mapping would be rejected | Make the requirement conditional via a SPARQL constraint |
| Host port 8080 was hardcoded | The stack would not start on machines where 8080 is reserved | Host ports are configurable in `.env` |

### What P2 must not break

- The Core API must remain the only service configured with the SPARQL Update endpoint.
- No query may be built by concatenating user input.
- Every new resource type needs a SHACL shape before it has a write path.
- Extraction must store short quotations only; the 500-character ceiling on
  `vox:context` is a licensing and privacy control, not a formatting choice.
