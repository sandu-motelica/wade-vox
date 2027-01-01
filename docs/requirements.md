# Requirements

How VoX covers the official WADe requirements. Status as of 1 January 2027.

- **Done**: implemented and verified by the listed test or check.
- **Partial**: implemented, with the stated gap.
- **Open**: not started.

Test names and results are described in [testing.md](testing.md).

## Project proposal

Source: [WADe project proposals](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/projects/index.html), VoX.

| ID | Requirement | Implementation | Status | Verification |
|---|---|---|---|---|
| V01 | Web browser tool, e.g. an extension | Chrome extension (Manifest V3) in `apps/extension/` | Partial: not yet tested as an installed extension | `check_extension.py`; [manual test](extension-manual-test.md) pending |
| V02 | Extract vocabularies from HTML | AngleSharp parsing in the Core API, spaCy term extraction in the NLP service | Done | `HtmlParsingTests`, NLP tests, `evaluate_extraction.py` |
| V03 | Multilingual vocabularies | English and Romanian SKOS labels with language tags, one preferred label per language | Done | NLP tests, SHACL shapes, queries `q02` and `q08` |
| V04 | Associate terms with a knowledge model | Ranked Wikidata and DBpedia candidates, confirmed or rejected by the user, who can undo both; any other IRI entered manually; one link per source. Relations between terms, added by the user or suggested from the public taxonomy and from Wikidata | Done | `DisambiguationTests`, `TermManagementTests`, `RelationTests` |
| V05 | Prototype focused on a specific domain | Learning & Research: dashboard, demo collection, public taxonomy of 717 computer science concepts | Done | `e2e_journeys.py`, `recommendation_e2e.py` |
| V06 | Internationalization | Interfaces in English and Romanian, language fallback marked, diacritic-insensitive search | Done; term explanations are still in English | `check_error_codes.py`, `check_extension.py`, `SearchTextTests` |
| V07 | Manage the extracted vocabularies | Create and delete collections; search, edit, link, relate and delete terms; export in four RDF formats; publish | Done; collections cannot be renamed | `TermManagementTests`, `e2e_journeys.py`, `validate_linked_data.py` |

## General requirements

Source: [WADe requirements and deliverables](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/web-projects.html).

| ID | Requirement | Implementation | Status | Verification |
|---|---|---|---|---|
| G01 | (Micro-)service-based Web application | Core API, NLP service, Recommendation API and triple store in separate containers | Done | CI Compose job; [containers](architecture/c4-container.md) |
| G02 | Recommendation microservice using content, profile and behavior | `services/recommendation-api/`, with read-only SPARQL access | Done | `recommendation_e2e.py`; [method](architecture/recommendation-method.md) |
| G03 | Application data described in RDF, based on existing models | Apache Jena Fuseki is the only data store; SKOS, Schema.org, Dublin Core and PROV-O, plus a small `vox:` vocabulary | Done | `RdfStoreIntegrationTests`, CI persistence check |
| G04 | Data queried with SPARQL | 33 queries in `semantic/queries/` and 4 inference rules in `semantic/rules/` | Done | `check_queries.py`, `RdfStoreIntegrationTests` |
| G05 | Valid HTML with schema.org and RDFa | Server-rendered pages for published concepts and collections | Done | `validate_linked_data.py` |
| G06 | A generated URL for each resource of interest | `/id/{name}` for published concepts and collections, as HTML+RDFa, Turtle, JSON-LD, RDF/XML or N-Triples; the dashboard shows the link | Done; public only after deployment | `LinkedDataAndReasoningTests`, `RetractionAndDereferencingTests`, `validate_linked_data.py` |
| G07 | Documented REST or GraphQL API | One OpenAPI 3.1 contract per REST service in `contracts/` | Partial: case studies missing | `ContractTests` in both services |
| G08 | Current Web engineering practices | Automated tests, GitHub Actions, modular services | Partial: wiki and issue tracking not published | `.github/workflows/ci.yml` |
| G09 | Open source and Creative Commons licenses | MIT for code, CC BY 4.0 for project data | Done | `LICENSE`, `DATA-LICENSE.md`, `THIRD-PARTY-NOTICES.md` |
| G10 | Implemented and deployed solution | Production Compose configuration prepared | Open | |
| G11 | Contributions stated by both members | To be written by the members in the wiki | Open | |

## Deliverables

| Deliverable | Status | Location or remaining work |
|---|---|---|
| Public wiki in English, with the required tags | Open | |
| Architecture and design | Partial | [architecture/](architecture/); component and sequence diagrams missing |
| API description with examples and case studies | Partial | [contracts/](../contracts/); case studies missing |
| Technical report, Scholarly HTML, at least 10 A4 pages | Open | |
| User guide, Scholarly HTML, at least 3 case studies | Open | Drafts in [user-guide/](user-guide/) |
| Video demonstration, 5–7 minutes | Open | |
| Deployed solution | Open | See below |

## Before deployment

1. The SHACL shapes, seed data and load script use the development address `https://example.org/vox/`. They must follow the configured `VOX_BASE_URI`; otherwise shapes that target `vox:` classes validate nothing.
2. The dashboard needs a static host and a reverse proxy that serves `/api`, `/rec` and `/id` at the root of the same origin.
3. Several variables in `.env.example` do not match the names read by `docker-compose.yml`, including the recommendation weights.
4. HTTPS, a permanent domain and a backup destination must be configured.
5. The `vox:` vocabulary terms have no page that describes them when their IRI is opened.

## Bonuses

Optional, and granted only for a complete, deployed solution.

| Bonus | Status |
|---|---|
| SHACL validation | Implemented: new vocabulary data is validated before it is stored; depends on item 1 above |
| Rule-based reasoning | Implemented as SPARQL rules, with the rule recorded for every derived statement |
| Interoperability, performance, security | Implemented and measured; see [testing.md](testing.md) |
| User experience | Partial: explained scores, two interface languages, basic accessibility |
| Machine learning | Pretrained spaCy models only |
| Solid | Not planned |
