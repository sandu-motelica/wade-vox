# Third-party notices

VoX depends on third-party software and services. This file records them and their
licences. Versions are pinned in the respective manifests and are listed here as
verified on 2026-12-17.

## Runtime services

| Component | Version | Licence |
|---|---|---|
| Apache Jena Fuseki (triple store, TDB2) | 6.x (container image pinned in `docker-compose.yml`) | Apache License 2.0 |
| Caddy (HTTPS and reverse proxy in a deployment) | 2.11.x (pinned in `apps/web/Dockerfile`) | Apache License 2.0 |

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
| QLever SPARQL endpoint for DBpedia (University of Freiburg) | https://github.com/ad-freiburg/qlever/wiki/Usage-and-privacy-information-for-the-QLever-SPARQL-endpoints — query-time limit per client, data CC BY-SA |
| DBpedia SPARQL endpoint | https://www.dbpedia.org/resources/sparql/ — fair-use endpoint, data CC BY-SA |

VoX sends a descriptive User-Agent, applies client-side rate limiting, caches
responses, and degrades gracefully when these endpoints are unavailable.

## Captured web content held in this repository

One directory contains text fetched from public web pages, kept so that extraction
runs against real HTML rather than invented fixtures. The content is **not** authored
by this project and remains under its original licence.

| Location | Source pages | Licence |
|---|---|---|
| `tests/fixtures/evaluation/*.html` | `en.wikipedia.org/wiki/Knowledge_graph`, `ro.wikipedia.org/wiki/Bază_de_date`, `ro.wikipedia.org/wiki/Limbaj_de_programare` | Wikipedia text, Creative Commons BY-SA — version as stated in each page's footer |
| `tests/fixtures/evaluation/en-http.html` | `developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Overview` | MDN Web Docs content, Creative Commons BY-SA — version as stated on the page |

Each evaluation fixture records its source URL in the matching `*.gold.json`, so a
reader can check any quoted sentence against the page it came from. The fixtures hold
lead sections only, reduced to plain paragraphs.

These files are development and test inputs. They are not redistributed by the
published extension, are not served by the API, and are not part of the vocabulary
data the project licenses under CC BY 4.0 — see `DATA-LICENSE.md` for what that
covers.
