# C4 level 2 — Containers

```mermaid
C4Container
  title VoX — Containers

  Person(student, "Student or researcher")

  Container_Boundary(vox, "VoX") {
    Container(ext, "Browser extension", "TypeScript, React, Manifest V3", "Captures the active page or selection after an explicit click")
    Container(web, "Dashboard", "TypeScript, React, Vite", "Collections, term review, mapping editor, graph, recommendations")
    Container(core, "Core API", "C# / ASP.NET Core 10, dotNetRDF", "The only writer to the graph. Validates with SHACL, mints URIs, orchestrates")
    Container(nlp, "NLP service", "Python, FastAPI, spaCy", "Language detection, lemmatization, candidate term extraction. Stateless")
    Container(rec, "Recommendation service", "C# / ASP.NET Core Minimal API", "Content, profile and behaviour scoring. Read-only on the graph")
    ContainerDb(fuseki, "Triple store", "Apache Jena Fuseki 6.1.0, TDB2", "Source of truth for all domain data. One named graph per collection")
  }

  System_Ext(wikidata, "Wikidata")
  System_Ext(dbpedia, "DBpedia")

  Rel(student, ext, "Clicks Analyze")
  Rel(student, web, "Reviews and manages")
  Rel(ext, core, "HTTPS REST")
  Rel(web, core, "HTTPS REST")
  Rel(core, nlp, "POST /internal/v1/extract", "HTTP, internal network")
  Rel(core, rec, "POST /internal/v1/recommendations", "HTTP, internal network")
  Rel(core, fuseki, "SPARQL Query and Update", "HTTP, internal network")
  Rel(rec, fuseki, "SPARQL Query only", "HTTP, internal network")
  Rel(core, wikidata, "Entity search, SPARQL", "HTTPS")
  Rel(core, dbpedia, "SPARQL", "HTTPS")
```

## Why these boundaries

**One writer.** Only the Core API is configured with the SPARQL Update endpoint. The
recommendation service is given the query endpoint and nothing else, so "read-only" is
a property of its configuration rather than a rule someone has to remember. See
`FusekiOptions`, where query and update URLs are separate settings.

**The recommender is a separate container, not a module.** The course requires a
micro-service providing content-based recommendations from tags, profile and
behaviour. Keeping it separate also keeps its scoring honest: it can only use what it
can query, which is the graph.

**The NLP service is stateless.** It takes text and returns terms. It has no database,
no user concept and no write access, so a bug there cannot corrupt the vocabulary.

**Fuseki is never public.** Its port is published on loopback only during development,
and in deployment it is reachable only on the internal Docker network. The SPARQL
Update endpoint is never exposed through the reverse proxy.

## Current state (end of P1)

| Container | State |
|---|---|
| Triple store | Implemented, persistent, SHACL-validated, 10 queries |
| Core API | Implemented for the P1 surface: collections, concepts, terms, gaps, provenance, export, candidates, health |
| NLP service | Not started (P2) |
| Browser extension | Not started (P2) |
| Dashboard | Not started (P2+) |
| Recommendation service | Not started (P4); its SPARQL query `q07` already exists and is tested |
