# Requirements

How VoX covers the official WADe requirements. Status as of 2 January 2027.

- **Done**: implemented and verified by the listed test or check.
- **Partial**: implemented, with the stated gap.
- **Open**: not started.

Test names and results are described in [testing.md](testing.md).

## Project proposal

Source: [WADe project proposals](https://profs.info.uaic.ro/sabin.buraga/teach/courses/wade/projects/index.html), VoX.

| ID | Requirement | Implementation | Status | Verification |
|---|---|---|---|---|
| V01 | Web browser tool, e.g. an extension | Chrome extension (Manifest V3) in `apps/extension/` | Done | `check_extension.py`; main steps checked by hand on the [deployed server](testing.md#deployed-server); full [manual test](extension-manual-test.md) pending |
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
| G04 | Data queried with SPARQL | 34 queries in `semantic/queries/` and 4 inference rules in `semantic/rules/` | Done | `check_queries.py`, `RdfStoreIntegrationTests` |
| G05 | Valid HTML with schema.org and RDFa | Server-rendered pages for published concepts and collections | Done | `validate_linked_data.py` |
| G06 | A generated URL for each resource of interest | `/id/{name}` for published concepts and collections and for public taxonomy topics, and `/vocab` for the ontology, as HTML+RDFa, Turtle, JSON-LD, RDF/XML or N-Triples; the dashboard shows the link | Done | `LinkedDataAndReasoningTests`, `RetractionAndDereferencingTests`, `validate_linked_data.py` |
| G07 | Documented REST or GraphQL API | One OpenAPI 3.1 contract per REST service in `contracts/` | Done | `ContractTests` in both services; [case studies](api-case-studies.md) |
| G08 | Current Web engineering practices | Automated tests, GitHub Actions, modular services | Partial: wiki not published, no issue tracking | `.github/workflows/ci.yml` |
| G09 | Open source and Creative Commons licenses | MIT for code, CC BY 4.0 for project data | Done | `LICENSE`, `DATA-LICENSE.md`, `THIRD-PARTY-NOTICES.md` |
| G10 | Implemented and deployed solution | Deployed on an AWS server at <https://vox-wade.duckdns.org>; one Compose command starts everything, with HTTPS and the initial data; see [deployment](deployment.md) | Done | [Deployed server](testing.md#deployed-server), `check_production_config.py`, CI Compose job |
| G11 | Contributions stated by both members | To be written by the members in [wiki/Contributions.md](wiki/Contributions.md) | Open | |

## Deliverables

| Deliverable | Status | Location or remaining work |
|---|---|---|
| Public wiki in English, with the required tags | Partial | Pages written in [wiki/](wiki/); to be published on GitHub |
| Architecture and design | Done | [architecture/](architecture/): context, container, component and sequence diagrams |
| API description with examples and case studies | Done | [contracts/](../contracts/), [API case studies](api-case-studies.md) |
| Technical report, Scholarly HTML, at least 10 A4 pages | Partial | [Written](technical-report/index.html), 28 pages; to be published with GitHub Pages |
| User guide, Scholarly HTML, at least 3 case studies | Partial | [Written](user-guide/index.html), 3 case studies; to be published with GitHub Pages |
| Video demonstration, 5–7 minutes | Open | |
| Deployed solution | Done | <https://vox-wade.duckdns.org>; [deployment guide](deployment.md) |

## Bonuses

Optional, and granted only for a complete, deployed solution.

| Bonus | Status |
|---|---|
| SHACL validation | Implemented: new vocabulary data is validated before it is stored |
| Rule-based reasoning | Implemented as SPARQL rules, with the rule recorded for every derived statement |
| Interoperability, performance, security | Implemented and measured; see [testing.md](testing.md) |
| User experience | Partial: explained scores, two interface languages, basic accessibility |
| Machine learning | Pretrained spaCy models only |
| Solid | Not planned |
