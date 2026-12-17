# Third-party notices

VoX depends on third-party software and services. This file records them and their
licences. Versions are pinned in the respective manifests and are listed here as
verified on 2026-12-17.

## Runtime services

| Component | Version | Licence |
|---|---|---|
| Apache Jena Fuseki (triple store, TDB2) | 6.x (container image pinned in `docker-compose.yml`) | Apache License 2.0 |

## .NET (Core API, Recommendation API)

| Package | Version | Licence |
|---|---|---|
| dotNetRDF | 3.5.2 | MIT |
| AngleSharp | 1.11.1 | MIT |
| ASP.NET Core / .NET | 10.0 | MIT |
| xUnit | pinned in test project | Apache License 2.0 |

## Python (NLP service)

| Package | Version | Licence |
|---|---|---|
| spaCy | 3.8.x | MIT |
| `en_core_web_sm` model | 3.8.0 | MIT |
| `ro_core_news_sm` model | 3.8.0 | MIT (model), training data: see model card |
| FastAPI | 0.1xx | MIT |
| pySHACL | 0.40.x | Apache License 2.0 |

## JavaScript / TypeScript (extension, dashboard)

Recorded in `apps/*/package.json`; notices regenerated before release.

## External services (no code redistributed)

| Service | Terms |
|---|---|
| Wikidata Query Service / API | https://foundation.wikimedia.org/wiki/Policy:Terms_of_Use — data CC0 |
| DBpedia SPARQL endpoint | https://www.dbpedia.org/resources/sparql/ — fair-use endpoint, data CC BY-SA |

VoX sends a descriptive User-Agent, applies client-side rate limiting, caches
responses, and degrades gracefully when these endpoints are unavailable.
