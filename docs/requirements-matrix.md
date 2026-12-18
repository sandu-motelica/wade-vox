# VoX — Requirements traceability matrix

**Status vocabulary**
- `DONE` — implemented **and** backed by referenced evidence (a test that runs, a recorded command output, or a reachable URL).
- `PARTIAL` — implemented in part, or implemented without sufficient evidence.
- `NOT DONE` — not started.

**Last updated:** 2026-12-18 (end of P6.1)
**Phases completed:** P0, P1, P2, P3, P4, P5, P6, P6.1 — deployment (P7) not started

**P6.1 totals:** 377 unit and service tests (275 Core API, 42 Recommendation API, 60
NLP) and 306 integration checks (95 end-to-end journeys, 90 security probes, 36 linked
data, 28 SPARQL queries, 25 recommendation end to end, 26 extension statics, 10 error
codes, 21 production configuration, plus SHACL on three graphs and two OpenAPI
contracts), all passing. Full record in `docs/test-evidence/P6.1-verification-run.md`;
the P6 record remains at `docs/test-evidence/P6-verification-run.md`.

Evidence paths are relative to the repository root. Recorded command transcripts live
in `docs/test-evidence/`.

---

## A. Requirements taken from the official project proposal (V01–V06)

Source: <https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/projects/index.html>, proposal 5 (VoX), verified 2026-12-17.

| ID | Official requirement (paraphrased) | Implementation | Status | Evidence |
|---|---|---|---|---|
| V01 | Web-browser tool, for instance a browser extension | Chromium Manifest V3 extension (`apps/extension/`): `activeTab` capture of the page or the current selection, term review with scores, explanations and source contexts, save into a collection | PARTIAL | Manifest, service worker, capture script and popup are implemented and exercised end to end against the running API (docs/test-evidence/P2-verification-run.md §5, screenshots in `docs/test-evidence/P2-screenshots/`). CI gates the manifest's permissions and CSP and forbids markup assignment. P3 added sign-in: the popup exchanges an identifier and password for a bearer token and stores no password (`apps/extension/src/api.js`). `scripts/build-extension.sh` produces the unpacked folder (10 files, 59 KB) and `docs/user-guide/extension-installation.md` documents the procedure. **Still not loaded in a browser** — `chrome://extensions` is closed to this automation and the refusal is recorded (P6 §7.3). P6 added what can be checked without one: `tests/integration/check_extension.py`, **25 static checks** covering the manifest shape, that it asks for `activeTab`/`scripting`/`storage` and nothing wider, the CSP, locale parity for both `_locales/` **and** the popup's own dictionary, every message key the markup asks for, and the absence of inline and remote script. The HTTP exchange the extension performs is covered by journey 2 of `e2e_journeys.py`. `docs/test-evidence/P6-extension-manual-test.md` is an explicit eight-step procedure for the part that needs a person. PARTIAL until somebody runs it |
| V02 | Extracts vocabulary from an HTML document | AngleSharp parsing with no requester registered (inert, no network), boilerplate and form removal, then spaCy over the extracted blocks | DONE | Five real public pages, EN and RO, 2.3%–7.6% of HTML kept as text (docs/test-evidence/P2-verification-run.md §1); 23 `HtmlParsingTests`, most asserting that scripts, navigation, forms, ads, cookie banners, hidden text and citation markers are *absent*; `Parsing_makes_no_network_request` (docs/test-evidence/P2-verification-run.md §4) |
| V03 | Vocabularies are multilingual | SKOS language-tagged labels (EN/RO), at most one `skos:prefLabel` per language enforced by SHACL; label resolution with explicit fallback; per-language NLP models | DONE | Extraction now runs in both languages on real pages, with Romanian-specific handling for enclitic definite articles, cedilla/comma-below diacritics and the capitalisation that defeats the lemmatizer (docs/test-evidence/P2-verification-run.md §3); 32 language tests; `q02` returns one concept denoted in EN and RO; `q08` reports coverage gaps |
| V04 | Each term is associated with a knowledge model: taxonomy, schema.org, DBpedia and/or Wikidata | `vox:ConceptMapping` with target IRI, source, method, score, status, explanation and provenance; SKOS relation materialised only on confirmation or manual entry | DONE | Context-aware ranking over live Wikidata and DBpedia with per-signal explainable scores (`GET …/concepts/{id}/candidates`); confirm, reject and manual correction (`POST …/mappings`), each written with `prov:generatedAtTime`, `prov:wasAttributedTo` and `vox:mappingMethod`. Observed ranking and exported provenance in docs/test-evidence/P3-verification-run.md §3; 17 `TermManagementTests` and 7 `DisambiguationTests`. A rejection is stored, not deleted, so a refused candidate is not re-proposed; only confirmed and manual mappings are exported |
| V05 | At least one prototype application focused on a specific domain | Domain: Learning & Research | PARTIAL | Domain fixed in `VoX_Implementation_Plan.md` §1; seed data is a research-domain concept scheme. P3 added the dashboard (`apps/web/`, React + TypeScript + Vite): sign-in, collection management, term search/filter/edit/delete and the candidate-review workflow. It type-checks and builds, and every endpoint it calls is covered by HTTP tests. P4 added the recommendations and profile screens. **The running UI is now screenshotted** — Chrome reached the dev server this phase, where it could not in P2/P3 — see `docs/test-evidence/P4-screenshots/`, including a score decomposition that sums to the displayed figure. Still PARTIAL: the domain prototype itself is thin, being a seed scheme and a **54-concept** public taxonomy rather than a substantial research vocabulary. P5 expanded it from 20 and gave it the hierarchy it lacked, and added the knowledge-graph view (`P5-screenshots/01-knowledge-graph-en.jpg`) |
| V06 | Internationalization aspects taken into consideration | Language tags throughout RDF, explicit fallback rather than silent substitution, closed language list validated before query time, Unicode preserved; detection treats a page's `lang` as a hint, not the truth | DONE | `q01` returns `usedFallback` per row; unsupported tag returns 400, not an empty result; a page declaring `lang="en"` with Romanian text is analysed as Romanian, and both verdicts are reported (docs/test-evidence/P2-verification-run.md §3). P3 stores the knowledge source's own labels and definitions on confirmation, in whatever languages it supplies, so a Romanian reader gets the Romanian label Wikidata knows. P5 **localized both client interfaces** into Romanian and English: the dashboard through `apps/web/src/i18n.tsx` (a typed dictionary whose key type is derived from the English one, so a key missing in Romanian fails the build rather than silently rendering English) with a switch in the header that persists and honours `navigator.languages` on first visit; the extension through `_locales/` for the strings Chrome itself renders (name, description, toolbar tooltip) plus `apps/extension/src/i18n.js` with its own switch, because `chrome.i18n` follows the *browser's* UI language and cannot be changed from inside an extension. Interface language is deliberately independent of content language — reading an English vocabulary through a Romanian interface is a normal thing to want, and the graph view exposes both selectors side by side (`P5-screenshots/02-knowledge-graph-ro.jpg`). Term search folds case but not diacritics (SPARQL 1.1 has no normalization function): `baza` does not match `bază`, recorded in `q13-search-terms.rq` and the user guide. **P6 reviewed the running interface and found four localization defects, all fixed** (P6 §7.1): the sign-in screen carried no translations and no language switch, so the first screen a Romanian speaker saw was English and became Romanian only after sign-in; the entity-linking review screen used no `t()` at all; the term filter rendered its own message key as text; and the term count hard-coded English pluralization, which leaves Romanian without the form it needs — replaced with a three-form rule (one *termen*, four *termeni*, twenty *de termeni*). The knowledge graph was also drawing its centre node in a different language from its neighbours, because the API returned no label for it. Screenshots in `docs/test-evidence/P6-screenshots/`. **P6.1 closed the three gaps that kept this PARTIAL.** (a) *Server-generated text:* every API failure now carries a stable `code` — 21 of them in `Models/ErrorCodes.cs` and in the OpenAPI enum — and each client renders its own sentence for it, so a failed sign-in in a Romanian dashboard reads "Identificatorul sau parola nu au fost recunoscute." The server's English `title` stays as a diagnostic, because it carries dynamic content a translation table cannot hold and it is what appears in a log; an unrecognised code falls back to it rather than to nothing. The 429 also returns `retryAfterSeconds` as a number, so the wait is said in the reader's language rather than parsed out of an English sentence. (b) *NLP messages:* they reach the user through `analysis_unavailable` and are localized by the same mechanism. (c) *The extension's own strings:* 19 hard-coded English messages, including every line of the extraction report, moved into `apps/extension/src/i18n.js`, whose `t()` gained named placeholders so a translation can put a number where its own grammar wants it. A fourth component, `TermEditor`, had no `t()` at all and was localized. One defect found in the browser: `<html lang>` was set only inside `setLanguage`, which runs when a user *changes* language — a **returning** Romanian user had their choice restored from storage without it, so Romanian text rendered under `lang="en"` and a screen reader read it with English phonetics; moved into an effect keyed on the language. **Diacritic-insensitive search, recorded as unsolved since P4, is now implemented**: seven characters are folded on both sides of the comparison — `ă â î ș ş ț ţ`, with `ș`/`ț` folded from both the comma-below and the older cedilla encoding, so matching does not depend on which decade a label was typed in. Measured: 11 of 11 spellings (`baza`, `bază`, `BAZA`, `cunoastere`, `cunoaștere`, `invatare`, `Învățare`, `stiinta`, `știință`, `ştiinţă`, `tara`) find their term; `xyz` finds none. Guards: `tests/integration/check_error_codes.py` (10 checks) compares the server's codes against both dashboard dictionaries and the contract in both directions; `check_extension.py` checks both languages fill the same placeholders; `SearchTextTests` checks the C# fold and the SPARQL fold still agree, because if they drift the search does not fail, it silently stops finding rows. Evidence: `docs/test-evidence/P6.1-verification-run.md` §2.3–2.4 | |

## B. Requirements taken from the official requirements & deliverables page (G01–G11)

Source: <https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/web-projects.html>, verified 2026-12-17.

| ID | Official requirement (paraphrased) | Implementation | Status | Evidence |
|---|---|---|---|---|
| G01 | (Micro-)service-based web application | Core API, NLP service, Recommendation service and Fuseki as separate containers on an internal network | DONE | **Four containers** run and report healthy. The NLP service publishes no port, holds no credentials and is not given the store's address; the recommendation service has the query endpoint only. "The Core API is the only writer" is therefore structural in both directions rather than a convention. The dashboard calls the recommender directly, not through the Core API, so neither service depends on the other being up (`docs/architecture/c4-container.md`) |
| G02 | Mandatory micro-service giving content-based recommendations using tags, user profile and user behaviour | Dedicated `services/recommendation-api`, read-only SPARQL access | DONE | Separate image and process on port 8082, with **no update or graph-store setting and no code that could use one** (`FusekiReadOptions`). All three required inputs are real and separately weighted: tags (SKOS scheme, neighbours and confirmed `skos:exactMatch` identifiers, `q15`), profile (weighted topic preferences and language, `q16`) and behaviour (time-decayed interactions by kind, `q17`), combined 0.50/0.30/0.20 with renormalisation when a signal has no evidence. Method adapted from the recommended paper, arXiv:1203.0332, with every divergence recorded in `docs/architecture/recommendation-method.md`. 42 tests; 25 end-to-end checks over live HTTP (`tests/integration/recommendation_e2e.py`); contract in `contracts/openapi-recommendation.yaml`; evidence in docs/test-evidence/P4-verification-run.md |
| G03 | All data managed by the application described in RDF, based on existing knowledge models | Fuseki/TDB2 is the only domain store, no SQL anywhere; SKOS, Schema.org, Dublin Core Terms and PROV-O reused, own `vox:` vocabulary only where no standard term exists | DONE (for the data that exists today) | Persistence gate: 414 triples survived container **destruction and recreation** (`docs/test-evidence/P1-integration-run.md` §8); write path in `VocabularyWriteService`; `docs/spike/P1-rdf-store.md` |
| G04 | Queries must use SPARQL | **Twenty-eight** versioned, parameterized queries plus four inference rules, all in files, executed by the Core API; property paths, aggregation, `EXISTS`/`NOT EXISTS` filtering and CONSTRUCT all used | DONE (for the features that exist today) | Every read endpoint is served by a query file; all thirteen execute against Fuseki (`Every_query_in_the_library_executes_against_the_store`) and against rdflib (`tests/integration/check_queries.py`). P3 added `q12` (account lookup) and `q13` (term search), the latter applying the dashboard's text search and status filter **inside SPARQL** rather than in application code. P4 added `q14`–`q17` (candidate pool, concept features, user preferences, user interactions), which are what the recommendation service ranks from: there is no fallback list and nothing hard-coded, so every recommendation traces to rows read from the store. P5 added `q18`–`q22` (public collections, public resource, concept graph, topic catalogue, and the CONSTRUCT allow-list that defines what publication discloses) and `semantic/rules/r01`–`r04`, which are SPARQL CONSTRUCTs loaded by the same library. P6 added `q23` (inference freshness), `q24` (the public collection allow-list), `q25` (scope narrowing before a dereference) and `q26` (collection titles). P6.1 added `q27` (every collection the catalog knows) and `q28` (collections whose entailments have fallen behind), which drive the automatic sweep; `q27` is the one read in the service that deliberately has no owner behind it, and it returns a list rather than a scope precisely so it cannot be handed to a request by accident. All **28** are checked by `tests/integration/check_queries.py`, each against a documented row count |
| G05 | Valid HTML output plus schema.org and RDFa constructs | Server-rendered public resource pages at `/id/concept/{id}`, with content negotiation | DONE | `GET /id/concept/{id}` serves HTML+RDFa 1.1, Turtle, JSON-LD and RDF/XML from one identifier. Validated by `tests/integration/validate_linked_data.py`, **36 checks, all passing**: the HTML parses under html5lib **strict**; **pyRdfa 3.6.3 extracts 16 triples**; every SKOS statement in the RDFa is backed by the Turtle; `schema:DefinedTerm` and `schema:DefinedTermSet` are checked against schema.org's live published type list. Two defects the validator caught were fixed: pyRdfa needed an explicit `media_type` (without it the page parses as XML and extraction silently yields zero), and the page was emitting both `http://schema.org/name` and `https://schema.org/...` until `schema:` was declared explicitly. Evidence: `docs/test-evidence/P5-verification-run.md` §7 |
| G06 | Each resource of interest exposed and shared via generated URL and/or QR code | Opaque, stable URIs under a configurable `VOX_BASE_URI`; content negotiation on the identifier's own path; export in four serializations | DONE | P5 added content negotiation on `/id/concept/{id}`. **P6 found that an IRI did not resolve at its own path**: identifiers are minted `{base}id/{localName}`, but the only route was the typed one, so an IRI copied out of the published RDF returned 404 — the one address a linked-data consumer will try. `/id/{localName}` now resolves any published identifier by dispatching on kind, with `/id/collection/{id}` added beside the concept alias. Verified: both kinds serve HTML+RDFa, Turtle, JSON-LD and RDF/XML, each with the right `Content-Type`; an unpublished identifier and a non-existent one return byte-identical 404s. A published collection discloses its title, description, licence and members and withholds `dcterms:creator` and `vox:inGraph` (`q24`, 45 triples on seed data), asserted by `A_collection_page_names_neither_its_owner_nor_its_graph`. The requirement reads "URL **and/or** QR code"; the URL half is complete and no QR code is generated |
| G07 | REST and/or GraphQL API, documented with OpenAPI, with usage examples | REST + OpenAPI contract in `contracts/openapi.yaml` | PARTIAL | Updated to 0.3.0-P3: **17 paths, 33 schemas**, HTTP bearer security scheme, and 400/401/404/409/422/503 documented with examples. Validated by `openapi-spec-validator`, and — new in P3 — by `ContractTests`, which reads the routes from the **running application** and asserts the two match in both directions. That test exists because a working P2 endpoint was silently absent from the contract after a duplicate YAML key overwrote it. P4 raised it to **0.4.0-P4** (20 paths, 38 schemas) with the profile and interaction endpoints, and added a second document, `contracts/openapi-recommendation.yaml` (0.1.0-P4), for the independently deployable recommendation service — which has its own `ContractTests` pair, matching the Core API's. Covers the implemented surface only; graph and sharing endpoints are P5 |
| G08 | Web engineering practice: documentation, TDD, modularity, bug reporting, source control | xUnit + pytest + GitHub Actions CI in five jobs (semantic assets, Core API against a real triple store, NLP service with both spaCy models, extension manifest and injection gates, compose build with a persistence gate and a stack health gate) | PARTIAL | `.github/workflows/ci.yml`; **377 tests, all passing, none skipped** (275 Core API + 42 Recommendation API + 60 NLP), plus **306 integration checks** against the live stack. P6 added three harnesses: `e2e_journeys.py` (95 checks over the eight named journeys), `security_probes.py` (74 probes in seven groups) and `performance.py` (latency, reasoning cost and four concurrency scenarios). Extraction quality is measured against a hand-annotated gold set rather than asserted, and the limits of that set are stated rather than glossed (P6 §5). P6 found and fixed **nine UI defects, three performance defects and four semantic or data defects**, each recorded with how it surfaced (`docs/test-evidence/P6-verification-run.md`). Two probe findings turned out to be faults in the probe and are recorded as such rather than deleted. P6.1 added two more harnesses (`check_error_codes.py`, `check_production_config.py`), 32 Core API tests and 16 probes, and found **thirteen further defects**, each recorded with how it surfaced (`docs/test-evidence/P6.1-verification-run.md` §3) — including one in a test rather than the code: a test asserting byte equality of a Turtle serialization failed once in a parallel run because no public query has an `ORDER BY` and SPARQL promises no order for a `CONSTRUCT`; the triples were identical, so the assertion was over-specified and now compares parsed graphs. The P6.1 scripts are not yet wired into CI. Wiki and issue tracking not yet published |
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
| User interaction / experience methods | Yes | PARTIAL | Two clients, both localized into Romanian and English with the interface language independent of the content language; explainable scores shown as a decomposition that sums to the figure displayed; derived relations drawn differently from asserted ones; empty states that say what to do next; errors announced with `role="alert"`. P6 reviewed the running interface and fixed nine defects (P6 §7.1), including a sign-in screen with no translations and no language switch, a collection list that showed opaque identifiers instead of the titles users had been required to supply, and a reasoning panel that could not report that its entailments were out of date. Accessibility: `aria-current` on the active tab, `role="img"` with a label on the graph SVG, keyboard-reachable nodes, `:focus-visible` styling, no animation to suppress. Not verified: rendering below 1552 px, which Chrome in this environment refused to produce |
| Description Logics reasoning and/or rule-based reasoning | Yes (rule-based) | PARTIAL | Four rules as SPARQL CONSTRUCTs (`semantic/rules/r01`–`r04`): the inverse of a hierarchy edge, the transitive closure of `skos:broader`, the symmetry of `skos:related` and scheme membership. Applied to a fixed point (always 2 rounds in measurement) and **materialized with provenance**: every derived triple carries a reified `rdf:Statement` naming the rule, so a consumer can tell a derivation from an assertion — in the page, in the export and in the graph view. P6 made the materialization honest over time: entailments are **retracted and re-derived** rather than accumulated, so a refresh is idempotent (15 retracted, 15 derived), deleting a concept retracts every entailment that rested on it, and a write marks the collection stale. Measured: a 40-concept chain derives 1599 triples in 1004 ms and reaches a fixed point. **P6.1 made it automatic and made provenance survive it.** A stale marking is now acted upon: `InferenceMaintenance.RefreshStaleAsync` sweeps the collections the catalog knows, refreshes those stale longer than a quiet period, and is driven by a `BackgroundService` that does nothing else, so the behaviour is tested by calling a method rather than by waiting for a tick. The quiet period matters for cost — saving an extraction marks a collection stale once per concept, and without it a single capture would reason once per concept to reach the state the last pass reaches alone. And **a relation a person asserted is no longer destroyed by retraction**: hand-asserted relations carry `vox:assertedAt` and `prov:wasAttributedTo`, and the retraction is guarded by `FILTER NOT EXISTS`, so what goes is the rule's claim and what stays is the person's. An overlapping relation therefore ends up attributed to the curator rather than to the rule — the stronger claim, since a rule that merely agrees with a person adds nothing to why the statement stands. Verified over three further refreshes: 3 of 3 attributions survive and the entailment count holds at a fixed point (`ProvenanceAndAutoRefreshTests`, 12 tests). **One defect this introduced, found by measuring rather than reading:** the store serializes writers, so an unbounded sweep working through a backlog held the writer for as long as the backlog took — a refresh a user asked for went from 936 ms to **11 885 ms** while one was running. Bounded to ten collections a sweep, oldest first; measured back at **1032 ms**. Bonus is only claimable once the whole project is complete and deployed |
| Interoperability, performance and/or security aspects | Yes | PARTIAL | **Interoperability:** four serializations round-trip without triple loss; RDFa extracted by pyRdfa and checked against the Turtle; Schema.org types checked against the published list. **Security:** **90** probes over authentication, cross-user isolation, XSS, SPARQL injection, SSRF, disclosure, rate limiting, input validation, secrets, legacy collection ownership and — new in P6.1 — the two surfaces that phase added, all passing; the one genuine gap they found — no rate limiting at all, 25 failed sign-ins in 8.2 s all answered 401 — was fixed with a per-address window and a per-identifier sign-in counter checked before PBKDF2 runs, verified at 15 of 25 refused with 429 and `Retry-After`. **Performance:** measured rather than asserted (P6 §6), and the measurement found three real defects: dereferencing scoped its query to every published graph in the system, so one page cost 2533 ms at 203 collections where its own graph costs 22 ms for byte-identical output; and two SPARQL cross products, one of which took a 25-concept export from 46 ms to 5040 ms. All three fixed, with before-and-after figures; P6.1 found and fixed a fourth, an unbounded background sweep starving user writes (2533→76 ms, 46→5040 ms reverted, 11 885→1032 ms). Concurrency: no lost updates, no cross-user leakage, and concurrent refreshes converge. **P6.1 also hardened the configuration a deployment starts from:** outside Development the API refuses a signing key containing a template marker and refuses a base URI on an IANA documentation domain. The first was a live hazard — the key in `.env.example` is 56 bytes, so it passed the length check, and a deployment that copied the template and missed that line would have started, validated and signed tokens with a key published in this repository. `docker-compose.prod.yml` closes the store and the NLP service to the host, and `tests/integration/check_production_config.py` renders the merged configuration and inspects it rather than trusting the file's comments — which is how a `ports: []` that Compose silently merges into a no-op was caught, in a file that claimed the triple store was unreachable while it was still published on 127.0.0.1:3030. Bonus is only claimable once the whole project is complete and deployed |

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

## G. Phase P2 summary

Scope: the browser extension, real HTML parsing, the NLP service, the extraction API,
the review interface, and verified isolation between users.

**Status of the 17 tracked requirements after P2: 5 DONE, 8 PARTIAL, 4 NOT DONE.**
P1 ended at 3 DONE, 8 PARTIAL, 6 NOT DONE.

| Moved this phase | From | To | Why |
|---|---|---|---|
| V02 extract vocabulary from HTML | NOT DONE | **DONE** | Real pages in two languages, 23 parser tests, measurements recorded |
| V03 multilingual vocabularies | PARTIAL | **DONE** | Both languages run end to end with language-specific handling |
| V01 browser tool | NOT DONE | **PARTIAL** | Implemented and exercised, but not yet loaded as a packed extension |
| G01 microservices | PARTIAL | PARTIAL | NLP service added; recommendation service is P4 |
| G07 OpenAPI | PARTIAL | PARTIAL | Extended to the P2 surface, still not the whole plan |
| G08 engineering practice | PARTIAL | PARTIAL | CI grew from 3 jobs to 5; 50 tests to 145 |

### The P2 gate

Isolation between users was the gate for this phase, because the plan's whole
authorization model rests on it and the store is configured with a union default graph
that would quietly merge every user's data.

Verified live, not only in tests: the same `COUNT` returns 995 unscoped, 174 scoped to
one collection, and 0 scoped to a graph the caller does not own; a second user asking
for the first user's collection by its exact identifier gets `404` on every read
endpoint and on the write endpoint; an absent header is `401`, never a default user.
`IRdfStore` exposes no read method without a `GraphScope`, so the compiler asks for it
at every call site. Evidence: `docs/test-evidence/P2-verification-run.md` §2, and
`GraphIsolationTests` (12 tests).

### Decisions taken during P2

| Decision | Reason |
|---|---|
| Extraction is two round trips, not one: analyse returns a proposal and stores nothing; a second call stores what the user kept | Nothing a page contains should become vocabulary without a person choosing it. Same principle as mappings staying candidates until confirmed |
| HTML is parsed in the Core API, not the extension | The rules for what counts as content must apply however a page arrives, and the parse must happen somewhere inert |
| AngleSharp is configured with **no requester** | A captured page cannot make the server fetch anything, which closes server-side request forgery through a capture |
| Ownership lives in a dedicated catalog graph | Resolving which graphs a user may query must not itself query every graph |
| A hand-written language detector instead of a library | General packages do badly on short, heading-heavy web text and handle diacritics inconsistently — and diacritics are the signal that identifies Romanian |
| A page's `lang` attribute is a hint, not the truth | Mislabelled pages are common; trusting the declaration routes Romanian through the English model, which lemmatizes it into nonsense |
| Occurrence IRIs are derived from concept, page and context | Re-extracting a page must correct the collection, not double it |
| `X-Vox-User` identification with no proof, labelled as such everywhere | Authorization can be built, tested and demonstrated now; replacing it with real tokens changes one middleware rather than every endpoint |

### Defects found and fixed during P2

| # | Defect | How it was found | Fix |
|---|---|---|---|
| 1 | `CreateCollectionRequest.ownerIdentifier` let a caller claim another user's identity — and since ownership drives read scope, read their data | Reviewing the contract after adding authorization | Owner comes from the authenticated caller; the field was removed from the contract |
| 2 | `DescribeAsync` silently returned nothing: a graph named via `default-graph-uri` is the request's *default* graph, not a named one, so its `GRAPH <g>` clause matched nothing. Every save then failed SHACL with a message about concept schemes, pointing at the wrong thing | A save that should have succeeded failed | Dropped the `GRAPH` clause and relied on the scope; `DescribeScopingTests` pins it. No library query used a `GRAPH` clause, so none was affected |
| 3 | The WebPage assertions used `schema:inLanguage` and `dcterms:date`; the shape requires `dcterms:language` and `prov:generatedAtTime` | The same failing save | Corrected; regression test added |
| 4 | Surface forms rebuilt by joining filtered tokens dropped the characters between them (`graphdata model`) | Reading real extraction output | Read the surface back from the document by character offset |
| 5 | Noun chunks and token runs both matched the same phrase, so frequencies doubled | A term showed f=6 for 3 occurrences | Deduplicate by character span |
| 6 | Romanian inflected forms did not merge (`Graf`/`Graful`/`Grafurile`) | Real Romanian page | Fold the enclitic definite article in the matching key only |
| 7 | `ele`/`elor` in that fold removed the plural marker too, so `bazele` became `baz` and never matched `baze` | Printing the fold table while writing the evidence | Removed both; the article there is `le`/`lor`. Nine pairs pinned by test |
| 8 | Capitalised Romanian nouns kept their inflection because the lemmatizer no-ops on them (`Baze de date` vs `baze de date`) | Printing spaCy's own tags | A capitalised token borrows the lemma the model gave the same lower-case form elsewhere in that document |
| 9 | Example code in articles produced high-ranking nonsense terms (`foaf`, `mbox`) | Real SPARQL article | Code blocks are skipped |
| 10 | Citation markers glued to words became terms (`limbajul D[4`) | Real Romanian page | Citation elements removed, and short bracketed numerals stripped from text |
| 11 | Saving the same page twice doubled every mention count | The provenance query in the evidence run returned each context twice | Occurrence IRIs derived from their content; a save replaces what that page contributed |
| 12 | The extension's status dot was red before configuration, because `/health` was sent an identifier the server does not require | Using the popup | Health is requested anonymously |
| 14 | `POST /collections/{id}/terms` was written into the OpenAPI document under a second copy of a path key that already existed, so YAML silently kept only the `get` and the save endpoint vanished from the contract — while the document stayed valid | Probing every documented path against the running API | Operations merged under one key; CI now rejects duplicate keys and fails if a documented path is not routed |
| 13 | A request body missing a required field returned 500 from the RDF writer, and an empty title returned 201 and stored a titleless collection. The DataAnnotations on the contracts were enforced by nothing | Checking the OpenAPI document against the running API | `AddValidation()` registered, so the existing annotations are enforced; `RequestValidationTests` pins the constraints |

### What P3 must not break

- No read path may call the store without a `GraphScope`. There is no unscoped overload; keep it that way.
- The union default graph must never be used for authorization.
- `DescribeAsync` and any scoped query must not reintroduce a `GRAPH` clause.
- Extraction must keep storing nothing until a person chooses the terms.
- The NLP service must keep receiving text, never a URL, and must never be given the
  store's address or credentials.
- The HTML parser must keep its requester unregistered.
- Nothing in the extension may assign to `innerHTML`; CI fails the build if it does.
- Every endpoint added in P3 must appear in `contracts/openapi.yaml` under a path key
  that does not already exist, and must be routed — CI checks both.

---

## H. Phase P3 summary

Scope: the five requested preconditions, then real authentication, the web dashboard,
collection and vocabulary management, term editing/search/filter/deletion, Wikidata
and DBpedia integration, context-aware disambiguation, explainable candidate ranking,
manual confirmation/rejection/correction, multilingual labels and provenance, and
persistent RDF with SHACL validation.

**Status of the 17 tracked requirements after P3: 6 DONE, 7 PARTIAL, 4 NOT DONE.**
P2 ended at 5 DONE, 8 PARTIAL, 4 NOT DONE.

**Exactly one requirement changed status this phase.** The four NOT DONE are unchanged
— G02 (recommendation service), G05 (RDFa pages), G10 (deployment) and G11 (team
contributions) all belong to later phases and none was in P3's scope. Most of P3's
work went into deepening requirements that were already PARTIAL or DONE, which does
not move a count.

| Requirement | From | To | Why |
|---|---|---|---|
| V04 terms linked to a knowledge model | PARTIAL | **DONE** | Live ranking with explainable scores, plus confirm/reject/correct written with full provenance |

Strengthened without changing status:

| Requirement | Status | What P3 added |
|---|---|---|
| G04 SPARQL drives features | DONE | `q13` applies the dashboard's search and status filters **inside SPARQL**, not in C# |
| G03 RDF is the source of truth | DONE | Extended to credentials: accounts are RDF in their own graph with their own SHACL shape — still no SQL anywhere |
| V01 browser tool | PARTIAL | Authenticates properly now; still not loaded in a real browser |
| V05 prototype application | PARTIAL | Dashboard implemented, type-checked and built; the running UI is not yet screenshotted |
| V06 internationalization | PARTIAL | Source labels and definitions stored per language; both UIs remain English-only |
| G07 OpenAPI | PARTIAL | 10 paths → 17, 23 schemas → 33, now checked against the running routes |
| G08 engineering practice | PARTIAL | 145 tests → 230; extraction quality now measured, not asserted |

### The P3 gate

Authentication was the gate, because P2 shipped isolation without it and the two are
easy to mistake for one another.

- **Isolation** (P1, unchanged) decides what an identity may read, by naming the
  caller's graphs as `default-graph-uri`. It was real in P2.
- **Authentication** (P3) proves the caller *is* that identity.

Isolation without authentication is a genuine property — users cannot reach each
other's graphs by accident or by a forgotten `FILTER` — but it is **not access
control**, because anyone could claim to be anyone. The `X-Vox-User` header is no
longer read anywhere in the codebase.

Verified by 17 `AuthenticationTests` written against forgery rather than happy paths:
a token signed with another key, an expired token, a token for another audience, an
`alg: none` token and a malformed token are each rejected; a wrong password and an
unknown identifier return byte-identical bodies and take the same time; no response
carries a hash, a salt or a password; and an account is unreachable through the widest
read the API offers.

### Decisions taken during P3

| Decision | Reason |
|---|---|
| Credentials are RDF in a dedicated accounts graph, not a side table | "RDF is the source of truth" is a project non-negotiable, and an exception for the one kind of data that must never leak would be the wrong exception. The graph is never in any caller's read scope, and a second SHACL shape refuses a hash on a `schema:Person` |
| PBKDF2-HMAC-SHA256 at 600,000 iterations, stored per account | Argon2id is the better choice and is not in the base library; this is the strongest option without a dependency. Storing the count per account lets it be raised later without invalidating anyone |
| `Vox:Auth:SigningKey` has no default and the API refuses to start without it | A default signing key in a repository lets anyone who has read it mint a token for any account — worse than no authentication, because it looks like security |
| A rejected mapping is written, not deleted | Deleting it loses the fact that a person said no, so the same wrong candidate is proposed again on the next run, forever |
| A manual mapping carries no confidence score | There is no model confidence behind an IRI a person typed. The SHACL model refuses one, so provenance cannot claim a machine produced it |
| Only confirmed and manual mappings are exported | A candidate nobody reviewed, or one somebody refused, would read in an export as though a person had agreed with it |
| The whole candidate ranking has one deadline, separate from the per-call timeout | DBpedia's public endpoint is often up but slow; three 10-second retries made an interactive request take 31.5 s. A partial answer now beats a complete one after half a minute |
| Token in `sessionStorage` and the `Authorization` header, never a cookie | Closing the tab ends the session, and with no cookie there is nothing for a cross-site request to replay — so the API needs no CSRF defence and its CORS policy forbids credentials |
| The dashboard's dev server proxies `/api` | With a same-origin API the token never crosses a preflight, and a CORS misconfiguration cannot quietly become the thing that makes the app work |
| The entity-detection weight was swept against the gold set, and the sweep is recorded in the source | A tuning constant with no recorded measurement behind it becomes a number nobody dares change |

### Defects found and fixed during P3

Sixteen, listed with how each surfaced in `docs/test-evidence/P3-verification-run.md`
§6. Four were found by the new HTTP tests on their first run (503, 400, `Accept`
negotiation, empty-collection export); five by measuring extraction against the
annotated gold set; five by running the real thing against the live knowledge bases.

Three are worth repeating here because no test of the existing code could have caught
them — the code did exactly what it was written to do, and the intent was wrong:

- `q10-export-collection.rq` published only `vox:Confirmed`, so every **manually
  corrected** mapping was silently dropped from every export.
- The same query exported **no mapping provenance at all** — the alignment without the
  record of who decided it, when, or how.
- Candidate ranking took **31.5 seconds** whenever DBpedia was slow.

### Known limitations after P3

- **The dashboard has not been screenshotted running.** Chrome in this environment
  cannot reach the stack's network namespace — the Core API is unreachable from it
  too, so this is not specific to the dashboard. It type-checks, builds, and every
  endpoint it calls is covered by HTTP tests against the real API.
- **Term search folds case but not diacritics.** SPARQL 1.1 has no normalization
  function, so `baza` does not match `bază`. Recorded in `q13-search-terms.rq` and in
  the user guide.
- **The evaluation set has one annotator**, who is the same agent that wrote the
  extractor. The figures are a regression baseline, not a measure of absolute quality.
  `ANNOTATION-GUIDE.md` says so.
- **Entity coverage is 0.310 overall** (English 0.190). Raising the entity weight
  improves it at a measured cost to English precision; the trade-off table is in
  `services/nlp/app/scoring.py`.
- **Both user interfaces are English-only.** The *data* is multilingual throughout; the
  chrome around it is not.
- **Pre-P3 collections are claimable.** Owner IRIs are derived from the identifier, so
  whoever first registers an identifier that was used as a P2 header inherits its
  collections. That header was never authentication, so nothing is weakened — but it
  is a migration consequence worth stating rather than discovering.
- **No password reset and no token revocation.** A lost password cannot be recovered
  (there is no address to send it to, by design) and a stolen token is valid until it
  expires.

### What P4 must not break

Everything in "What P3 must not break" still holds, plus:

- The accounts graph must never enter a caller's read scope. It is not in one today by
  construction, not by a check — keep it that way.
- No endpoint may return a password hash, a salt, or an iteration count.
- Login must keep answering identically for a wrong password and an unknown
  identifier, and must keep taking the same time for both.
- A rejected mapping must stay recorded and stay out of exports.
- A manual mapping must never acquire a machine confidence score.
- An edit must keep a term's occurrences and mappings; a delete must keep cascading to
  them.
- External knowledge sources must keep failing loudly: `available: false` with a
  reason, never silently fewer candidates.

## I. Phase P4 summary

Phase P4 built the recommendation microservice, the RDF-backed profile and interaction
model that feeds it, and the dashboard screens that use both.

### Status after P4

| Status | Count | Requirements |
|---|---|---|
| DONE | **8** | V02, V03, V04, G01, G02, G03, G04, G09 |
| PARTIAL | **6** | V01, V05, V06, G06, G07, G08 |
| NOT DONE | **3** | G05, G10, G11 |

Counted from the rows above, not estimated. P3 ended 6 / 7 / 4.

### Changed status in P4

| Requirement | Was | Now | Why |
|---|---|---|---|
| G02 recommendation microservice | NOT DONE | **DONE** | Separate deployable service ranking from real SPARQL over tags, profile and behaviour, with published weights and explanations |
| G01 microservice architecture | PARTIAL | **DONE** | The fourth container exists; the read-only boundary is structural, and no service depends on another being up |

### Strengthened without changing status

| Requirement | What P4 added |
|---|---|
| G04 SPARQL | Four new queries (`q14`–`q17`); 17 in the gate, all executing against both Fuseki and rdflib |
| G07 OpenAPI | Core raised to 0.4.0-P4; a second contract for the recommendation service, with its own bidirectional route tests |
| G08 practice | 284 automated tests plus 25 live end-to-end checks; seven defects recorded with how each surfaced |
| V05 prototype | Recommendations and profile screens; the running UI screenshotted for the first time |

### The ownership defect P3 left behind

P3 derived the owner IRI from the identifier: `Deterministic(UserPrefix, "alice")`.
Ownership was therefore a function of the *name*, with two consequences — the first
person to register a name inherited everything stored under the P2 `X-Vox-User`
header, and a released name would carry its data to whoever took it next.

P4 mints the owner IRI at registration (`VoxUri.Mint`), so it is unguessable and
unrelated to the name. `CollectionCatalog.OwnerUriFor` was removed outright rather
than deprecated, because a function that maps a name to an owner is the defect itself;
callers now pass the `Uri` they resolved from the authenticated account.

Two related gains came with it. The collection graph now records the owner's *opaque
local name* as `schema:identifier` instead of the login name, which matters because
exports are passed around. And `A_new_account_inherits_no_collection_from_a_legacy_owner_iri`
asserts the orphaned direction is the one that fails: legacy data stays unreachable
rather than being handed to a stranger.

### Decisions recorded

1. **The recommender reads, and cannot write.** Not a rule to remember —
   `FusekiReadOptions` has no update property and no code path that could use one.
2. **It is not a shared library with the Core API.** Reusing the Core's RDF layer
   would drag the write path, the SHACL validator and the HTML parser into a service
   needing none of them, and would make "read-only" a convention again.
3. **It trusts the signed `vox:owner` claim; the Core API does not.** The Core looks
   the owner up in the account record. That record sits beside password hashes, and a
   read-only recommender has no business reading that graph. Trusting a signed claim
   is not trusting a header — the P2 header had no signature.
4. **The P1 preference model was reused, not replaced.** A first attempt appended a
   parallel vocabulary (`vox:prefersTopic`, `vox:interactionKind`, …) and a duplicate
   SHACL shape. The repository already had a *richer* model — `vox:TopicPreference`
   with weights and six `vox:InteractionType` instances — so both appends were
   reverted and the existing terms used.
5. **Preferences replace; interactions append.** A user who removes a topic expects it
   gone, so a merge would make removal impossible. A dismissal must survive, so
   interactions are never updated in place.
6. **Weights are declared, not implied.** A preference carries a weight in [0,1], which
   is what lets the profile signal rank rather than merely filter.
7. **A signal with no evidence is renormalised away, not scored zero.** Otherwise a new
   user's best possible score is capped at the share of weights they have evidence for,
   which penalises them for being new.
8. **Dismissals suppress; so does everything else the user acted on.** A recommendation
   should be something new, and a liked concept is maximally similar to itself.
9. **Duplicates are merged by identity, never by similarity.** Only a shared confirmed
   `skos:exactMatch` target merges two concepts. A shared scheme does not.
10. **The public taxonomy is owned by a `prov:Agent`, not a `schema:Person`.** `id:vox-project`
    satisfies the SHACL `dcterms:creator` requirement while remaining something no
    account can ever own or claim.
11. **No invented accuracy number.** There is no ground truth for this vocabulary, so
    no precision or recall figure is reported. The evidence is behavioural.

### Known limitations after P4

- **The ranking is uncalibrated.** Weights (0.50/0.30/0.20), interaction type weights
  and the 30-day half-life are reasoned defaults, not measurements. They are published
  at `/api/v1/recommendations/method` so they can be inspected and disputed.
- **Representativeness is a substitution.** The paper uses term frequency in a document
  body; a SKOS concept has no body, so a uniform `1/|F(c)|` share is used instead. It is
  a weaker signal, and `docs/architecture/recommendation-method.md` says so.
- **The pool is small.** 20 public concepts plus the caller's own. Popularity over 20
  concepts is coarse, and the cold-start ranking in particular would behave differently
  at scale.
- **Past behaviour can outweigh a freshly declared preference.** Visible in
  `03-ranking-after-preference-change.jpg`: a concept outside the newly declared topics
  still leads, because content and behaviour together outweigh profile. The explanation
  says so plainly ("Outside the topics you declared"), which is the honest behaviour,
  but whether it is the *desirable* behaviour is a question for calibration.
- **The dashboard is still English-only** (V06). The recommender returns Romanian
  labels and marks fallbacks, but the interface chrome is not translated.
- **Topic choices in the profile screen are a hard-coded list** of the five public
  schemes, rather than being read from the store. One more query would fix it; it is not
  written yet.

### What P5 must not break

- The recommendation service must stay write-free. If a feature seems to need it to
  write, the write belongs in the Core API.
- Suppression of engaged concepts, and removal rather than down-ranking of dismissals.
- The minted owner IRI. Nothing may reintroduce a name-to-owner function.
- The two contract test pairs: both services' routes must match their documents in
  both directions.
- The profile graph must stay out of the recommendable candidate scope, so a stray
  profile triple can never become a recommendable concept.

---

## J. Phase P5 summary

**Linked Data, SHACL and semantic reasoning.** Evidence:
`docs/test-evidence/P5-verification-run.md` and `docs/test-evidence/P5-screenshots/`.

### Status after P5

| Status | Count | Requirements |
|---|---|---|
| DONE | **9** | V02, V03, V04, G01, G02, G03, G04, G05, G09 |
| PARTIAL | **6** | V01, V05, V06, G06, G07, G08 |
| NOT DONE | **2** | G10, G11 |

Counted from the rows above, not estimated. P4 ended 8 / 6 / 3.

### Changed status in P5

| Requirement | Was | Now | Why |
|---|---|---|---|
| G05 HTML + schema.org + RDFa | NOT DONE | **DONE** | Dereferenceable resource pages with RDFa 1.1 and Schema.org, validated by html5lib strict, pyRdfa and schema.org's own type list — 36 checks |

### Strengthened without changing status

| Requirement | What P5 added |
|---|---|
| V05 domain prototype | Public taxonomy 20 → **54 concepts** with a real hierarchy; the knowledge-graph view with filtering and navigation. Still PARTIAL: 54 concepts is a teaching vocabulary, not a research one |
| V06 internationalization | **Both interfaces localized** into Romanian and English, with interface language separate from content language. Still PARTIAL: diacritic-insensitive search remains unsolved (SPARQL 1.1 has no normalization function), and the NLP service's own messages are not translated |
| G06 resource sharing | `/id/concept/{id}` is the shared URL, created by an explicit owner decision and revocable; the data is still exported in four serializations. Still PARTIAL: no QR code, and only concepts dereference — collections do not yet have their own page |
| G07 OpenAPI | Raised to **0.5.0-P5**: five new paths (`/id/concept/{id}`, visibility ×2, inferences ×2, graph, topics), six new schemas. Both contract tests still pass in both directions |
| G08 practice | **304 automated tests** (202 + 42 + 60), up from 284; two new integration gates; ten defects recorded with how each surfaced |

### The reasoning requirement, specifically

The brief asked for SKOS/RDFS reasoning with *demonstrated* inferences, before-and-after
examples, and inferred relations used in *real* functionality. All three are evidenced
in §4 and §5 of the verification run:

- **Before/after** on a purpose-built fixture: 17 triples added in 2 rounds, listed
  individually with the rule that produced each.
- **Authority stated per rule.** r01 is SKOS §8.1, r02 is S22/S23, r03 is the symmetry
  of `skos:related` with the S27 disjointness respected. **r04 is not a SKOS entailment**
  and says so in its own header and in the ontology.
- **Used for real:** the recommender's neighbour features went 15 → 118 over the public
  taxonomy, and the graph view marks derived edges dashed so an inference remains
  auditable rather than passing as something a person asserted.

### Decisions recorded

- **Reasoning is materialized per collection graph, never dataset-wide.** A reasoner over
  the union default graph could entail a triple in one user's collection from another
  user's data, which would turn inference into a disclosure channel between accounts.
  This is why there is no Fuseki dataset reasoner in the stack and no route that reasons
  over more than one graph.
- **Visibility lives in the catalog graph, beside the ownership edge** — never in the
  collection's own graph. A collection must not be able to assert that it is public,
  because that assertion is the thing publication is decided on.
- **404 covers both "no such concept" and "not published".** Distinguishing them would
  let anyone enumerate private collections by probing identifiers and reading status codes.
- **`Accept: */*` is answered with Turtle, not HTML.** A client expressing no preference
  at a resource IRI is far more likely to be a data client than a browser.
- **The public taxonomy is materialized by the Core API at start-up**, not by the load
  script, because the Core API is the only writer to the triple store and the taxonomy
  belongs to no user who could trigger it.
- **Identifiers resolved from Wikipedia article titles, not label search.** An enwiki
  title is a unique key by construction, so the mapping needs no tie-breaking heuristic.
  One of 35 did not resolve and was dropped rather than guessed.
- **Interface language is independent of content language**, in both clients.

### The legacy ownership issue — confirmed resolved

P4 replaced the derived owner IRI with a minted one. P5 re-confirms it rather than
assuming it:

- `ProfileAndOwnershipTests` passes in the 202-test run, including
  `Two_accounts_registered_with_the_same_name_in_turn_do_not_share_data` (owner IRIs
  differ rather than being a function of the name) and the orphan test (a collection
  written under a legacy derived IRI stays unreadable — the safe direction to fail in).
- `docs/architecture/uri-policy.md` **had been left stating the opposite** — that "the
  pseudonymous identifier maps deterministically to one `schema:Person` resource" — which
  was true in P3 and false from P4. The section is rewritten to describe the defect, the
  minted IRI, and the one thing still derived from the identifier: the `vox:Account`
  resource a login looks up, which has to be, because the identifier is the key the
  lookup has.

### Defects found and fixed during P5

Ten, listed with how each surfaced in `P5-verification-run.md` §11. The one worth
reading is **#9**: `r04-scheme-membership` filtered only the scheme being added rather
than any scheme, so in a graph holding several schemes it granted a concept a second
membership — putting SPARQL into "Data systems" when run over the public taxonomy,
exactly the situation its own header said it must not be run in. SKOS permits a concept
in two schemes, so no validator complained; it simply made a topic mean something its
curator had not said. It was caught by the recommendation end-to-end gate reporting a
candidate pool of 55 where 54 was expected.

### Known limitations after P5

- **Only concepts dereference.** `/id/collection/{id}` and `/id/page/{id}` are not
  implemented, so the "In" link on a resource page points at an IRI that does not
  resolve. The publication machinery is per collection; only the page is missing.
- **The public resource page does not mark inferred relations.** The graph view does,
  but `q22` does not carry the provenance flag, so a reader of the public page cannot
  tell a derived `skos:broader` from an asserted one.
- **Reasoning is manual per collection.** An owner must press the button; nothing
  re-materializes after a later edit, so a collection can drift out of date until it is
  run again. Only the public taxonomy is materialized automatically, at start-up.
- **No incremental retraction.** Rules only add. If a user deletes an asserted
  `skos:narrower`, the inferred `skos:broader` and the transitive closure built on it
  stay until the graph is reloaded. Nothing in the UI says so.
- **The NLP service's messages are not localized**, and neither are API error titles,
  which both clients display verbatim. Interface localization covers the two front ends
  only.
- **Diacritic-insensitive search is still unsolved** (V06): `baza` does not match `bază`.
- **Manual extension validation is partial.** The extension builds (13 files) and its
  locale files are checked into the build's completeness gate, but it was not loaded
  into Chrome and driven through a capture this phase; the popup's Romanian rendering is
  unverified in the browser.
- **Schema.org validation used the published type list, not the Rich Results Test.**
  Google's validator is not reachable from an automated local run, so `DefinedTerm` and
  `DefinedTermSet` are confirmed to exist as real Schema.org types rather than confirmed
  to produce a rich result.
- **W3C's Nu HTML validator was not used.** Validation was done locally with html5lib in
  strict mode, which parses the document and reports errors, but it is not the same tool
  and does not check every conformance rule the W3C service does.

### What P6 must not break

- Reasoning stays per named graph. No dataset-level reasoner, no rule run over a union.
- Visibility stays in the catalog graph; nothing may let a collection assert its own
  publication.
- The three privacy layers behind `/id/`: scope, the `q22` allow-list, and the
  `PublicResource` record shape. Adding a field to that record is a publication decision.
- 404 must keep covering both the missing and the unpublished case.
- `/id/` must stay outside `/api/v1/` and keep its anonymous read.
- The key type derived from the English dictionary, so a missing Romanian string stays a
  build failure rather than a silent English fallback.

---

## K. Phase P6 summary — integration, testing, security and quality assurance

Evidence: `docs/test-evidence/P6-verification-run.md`, screenshots in
`docs/test-evidence/P6-screenshots/`, manual procedure in
`docs/test-evidence/P6-extension-manual-test.md`.

### The brief's seven items, audited against what was actually built

| # | Asked for | Status | What was done, and what was not |
|---|---|---|---|
| 1 | Recompute or retract outdated inferences; dereferenceable collection URIs; distinguish asserted from inferred | **DONE** | Entailments are retracted and re-derived rather than accumulated; a refresh is idempotent (15 retracted, 15 derived); every write marks the collection stale; deleting a concept retracts every entailment that rested on it. `/id/{localName}` resolves an identifier at the path its IRI actually has — it did not before — and a published collection is dereferenceable in four representations. Derived relations carry a reified statement naming the rule, now in the export as well as the page: the export allow-list was dropping every derived relation and every marking. Four further defects found and fixed: a concept could not be created under a parent in its own collection; deleting one left dangling references and reasoning resurrected it; and two SPARQL cross products |
| 2 | Complete end-to-end testing of eight journeys | **DONE** | `tests/integration/e2e_journeys.py`, **95 checks**, all eight journeys, each on its own account. Several assumed response shapes were wrong and were corrected against the running API rather than the other way round |
| 3 | Security validation across seven areas | **DONE** | `tests/integration/security_probes.py`, **74 probes**, all passing. One genuine gap found — no rate limiting of any kind — and fixed with two limiters, verified. Two findings were faults in the probe, not the code, and are recorded as such |
| 4 | Extraction accuracy on a larger independently annotated dataset | **PARTIAL** | Measured and reported: P@10 0.750, P@20 0.688, R@20 0.483, F1@20 0.563 over 133 annotated terms in 4 documents. **The dataset was neither enlarged nor made independent.** One annotator, no inter-annotator agreement; a genuinely independent set means downloading a third-party corpus, which this session's rules place outside what may be fetched unasked, and those corpora are scientific abstracts rather than web pages. Reported as a regression baseline, not as evidence of quality |
| 5 | Performance and basic concurrent load testing | **DONE** | `tests/integration/performance.py`: latency distributions for 12 endpoints, reasoning cost against hierarchy size, and four concurrency scenarios. No correctness problem under load — no lost updates, no cross-user leakage, concurrent refreshes converge. The measurement found three real performance defects, all fixed with before-and-after figures; the largest took a public page from 2533 ms to 76 ms |
| 6 | UI/UX, responsiveness, accessibility, error handling, consistency; the extension in Chrome or a manual procedure | **PARTIAL** | Nine UI defects found and fixed, five screenshots. **Two things were not verified:** rendering below 1552 px, because Chrome in this environment refused to resize smaller, so the single breakpoint was reasoned about rather than rendered; and the extension in a browser, because `chrome://extensions` is closed to this automation. For the extension, 25 static checks and an explicit eight-step manual procedure stand in its place |
| 7 | Audit every requirement with concrete evidence | **DONE** | This section and the rows above |

### Status changes in this phase

| ID | Was | Now | Why |
|---|---|---|---|
| G06 | PARTIAL | **DONE** | An identifier now resolves at its own IRI path, for both concepts and collections, in four representations. The requirement reads "URL and/or QR code"; the URL half is complete |
| G04 | DONE | **DONE** | 22 queries became 26 |
| Rule-based reasoning (bonus) | NOT DONE | **PARTIAL** | Four rules applied to a fixed point, materialized with provenance, and now retracted and recomputed rather than accumulated |
| UX methods (bonus) | NOT DONE | **PARTIAL** | Both clients localized and reviewed in the browser; nine defects fixed |
| V01, V05, V06, G07, G08, G10, G11 | unchanged | unchanged | V01 still needs a person to load the extension; G10 and G11 are P7 and the team's own work |

### Not done, and not claimed

- The extraction dataset was not enlarged or independently annotated (item 4).
- The extension was not run in a browser (item 6, V01).
- Responsive rendering below 1552 px was not observed (item 6).
- Deployment (G10) and team contributions (G11) are untouched; P7 was not started.

---

## L. Phase P6.1 summary — final pre-deployment fixes

Evidence: `docs/test-evidence/P6.1-verification-run.md`, screenshots in
`docs/test-evidence/P6.1-screenshots/`, manual procedure in
`docs/test-evidence/P6-extension-manual-test.md` (new section T6b).

### The brief's eleven items, audited against what was actually built

| # | Asked for | Status | What was done, and what was not |
|---|---|---|---|
| 1 | Automatically invalidate or recompute stale inferences after RDF modifications | **DONE** | A stale marking is now acted upon rather than only written. A bounded sweep refreshes collections quiet for longer than a configured period; the worker does nothing but drive it, so the behaviour is tested by calling a method. Four regression tests: a stale collection is refreshed, one inside its quiet period is left, a clean one is unchanged, and a sweep derives nothing across two collections. **A defect this introduced was found by measuring:** an unbounded sweep held the single writer for as long as its backlog took, and a user's own refresh went from 936 ms to 11 885 ms. Bounded to ten per sweep, oldest first; measured back at 1032 ms |
| 2 | Preserve provenance when manually asserted and inferred relationships overlap | **DONE** | Retraction used to delete every triple carrying a rule marking, including one a curator had asserted that a rule also derived — the fact survived, the attribution did not. Hand-asserted relations now carry `vox:assertedAt` and `prov:wasAttributedTo`, retraction is guarded by `FILTER NOT EXISTS`, and the order of the two delete operations is load-bearing. Verified over three refreshes with attribution intact and the graph at a fixed point. The agent is the owner's opaque pseudonym, so nothing personal enters the graph, and the published representations carry neither the agent nor the timestamp — publishing a vocabulary says it is public, not who wrote which line |
| 3 | Improve Romanian and English localization, including API errors and NLP messages | **DONE** | 21 stable error codes, both clients rendering their own sentence for each, `retryAfterSeconds` as a number, the extension's 19 hard-coded report strings moved into its dictionary with named placeholders, and a fourth unlocalized component found and fixed. One defect found in the browser: `<html lang>` stayed `en` for a *returning* Romanian user. Three guards added. See V06 |
| 4 | Diacritic-insensitive vocabulary search | **DONE** | Seven characters folded on both sides, including both the comma-below and the older cedilla encodings of `ș` and `ț`. 11 of 11 spellings find their term; the empty query still returns everything and a nonsense query still returns nothing. A unit test compares the generated SPARQL fold against the C# fold, because drift would not fail — it would silently stop finding rows. This closes a limitation recorded since P4 |
| 5 | Verify responsive layouts on mobile, tablet and desktop | **DONE** | Chrome in this environment still refuses to resize below roughly 1552 px, so the production build was loaded into frames at 390, 768 and 1280 px, where a media query genuinely evaluates against the frame's viewport. No horizontal page scroll at any width on any of the three screens checked; at 390 the terms table scrolls inside its own box while the page does not, which is what the P6 fix intended and what had never been observed. **Also fixed here:** `vite preview` had no API proxy, so the production build could not reach the API locally at all — everything ever exercised was the development build, which is not the artefact that gets deployed. **Not covered:** touch targets under a finger, the on-screen keyboard and OS font scaling, none of which a frame reproduces |
| 6 | Complete Chrome extension validation, or exact manual instructions | **PARTIAL** | `chrome://extensions` is still closed to this automation, so the extension still has not run as an extension. What changed: the popup's real code was executed for the first time, served over HTTP into a frame with the five `chrome.*` APIs it uses stubbed. An English browser with a Romanian preference stored produced a fully Romanian popup with `lang="ro"`, the in-popup switch flipped it live, and every report message rendered with its placeholders filled. **Still not covered:** installation, the content script, the service worker, and the message passing between them. The manual procedure gained a new T6b for exactly the strings this phase localized |
| 7 | Verify authentication, ownership isolation and legacy collection protection | **DONE** | Groups A, B and G of the security probes, unchanged and passing, plus a new group H for the two surfaces this phase added — 90 probes in total |
| 8 | Prepare secure, hosting-independent production configuration | **DONE** | A plain Compose overlay with no provider-specific service and nothing to provision. Two validation gaps closed, one of them a live hazard: the 56-byte placeholder signing key passed the length check. 16 unit tests and 21 configuration checks that inspect the *merged* configuration rather than the file, which is how a no-op `ports: []` was caught. **Deliberately not done:** TLS, reverse proxy, registry, DNS, backup destination — those differ per host, and one host's answer here would be wrong everywhere else |
| 9 | Verify RDF persistence, backup and restoration | **DONE** | Backup and restore scripts using N-Quads, so the named graphs that carry the authorization boundary survive the round trip. Measured on a throwaway container so the live dataset was never touched: 120,171 quads across 2,728 graphs, a backup→restore→backup round trip **identical as sets**, full recovery across a process restart, and the authorization boundary still scoped after the restore |
| 10 | Run all unit, integration, security and regression tests | **DONE** | 377 tests and 306 integration checks, all passing, plus SHACL on three graphs and both OpenAPI contracts. One pre-existing test was over-specified and was fixed |
| 11 | Audit all official WADe requirements and update the requirements matrix | **DONE** | This section and the rows above |

### Status changes in this phase

| ID | Was | Now | Why |
|---|---|---|---|
| V06 | PARTIAL | **DONE** | The three things that kept it partial are closed: API error text, the NLP service's messages and the extension's own strings are all localized by stable code, and diacritic-insensitive search — a limitation recorded since P4 — is implemented and measured |
| G04 | DONE | **DONE** | 26 queries became 28 |
| G08 | PARTIAL | PARTIAL | 327 tests became 377 and 255 checks became 306, but the wiki and issue tracking are still unpublished and the P6.1 scripts are not in CI |
| Rule-based reasoning (bonus) | PARTIAL | PARTIAL | Reasoning is now automatic, and provenance survives retraction. Still PARTIAL only because every bonus depends on the project being complete and deployed |
| Interoperability/performance/security (bonus) | PARTIAL | PARTIAL | 74 probes became 90; production configuration hardened. Same reason |
| V01, G06, G07, G10, G11 | unchanged | unchanged | V01 still needs a person to load the extension; G06's QR half is not built; G10 is P7; G11 is the team's own work |

### Not done, and not claimed

- **The extension has still not run as an extension** (V01, item 6). Its popup has, with
  stubbed host APIs; its content script and service worker have not.
- **Extraction accuracy is unchanged and still self-annotated** — 133 terms, 4
  documents, one annotator, F1@20 0.563. The brief did not ask for it and it was not
  re-measured.
- **Rate limiting remains in-process**, so it does not survive a restart and is not
  shared between replicas.
- **The automatic sweep is per-process**, so two Core API replicas would both sweep. The
  work is idempotent, so the result is correct but duplicated.
- **No QR code** (G06).
- **Responsive rendering was verified in frames, not on a device.**
- **Deployment (G10) and team contributions (G11) are untouched.** P7 was not started.

### Is it ready for production deployment?

The application is **functionally ready** and **not yet deployable as it stands**. What
P6.1 set out to finish is finished: reasoning maintains itself, provenance survives it,
both languages are complete, search behaves the way a Romanian speaker expects, the
layouts have been seen at three widths, ownership isolation is probed, the data can be
backed up and restored, and a configuration that would have shipped a published signing
key now refuses to start.

What stands between this and production is not application work. It is TLS, a reverse
proxy, a DNS name, a real `VOX_BASE_URI` — minted identifiers are permanent, so that
value cannot be guessed and changed later — a backup destination with the restore
rehearsed against it, and a rate limiter in front if more than one replica ever runs.
Those are P7, and P7 has not been started.
