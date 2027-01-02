# Sources of containers.svg and data-model.svg

The other diagrams come from `docs/architecture/`. All were rendered with Mermaid 11.

```mermaid
flowchart TB
  U(["Student or researcher"])
  X["Browser extension<br/>JavaScript, Manifest V3"]
  D["Dashboard<br/>React, TypeScript"]
  subgraph server["Server (Docker Compose)"]
    P["Reverse proxy<br/>Caddy, HTTPS"]
    C["Core API<br/>ASP.NET Core, dotNetRDF"]
    R["Recommendation API<br/>ASP.NET Core"]
    N["NLP service<br/>Python, FastAPI, spaCy"]
    F[("Triple store<br/>Apache Jena Fuseki, TDB2")]
  end
  W["Wikidata"]
  B["DBpedia"]
  U --> X & D
  X & D -- "REST, HTTPS" --> P
  P -- "/api, /id, /vocab" --> C
  P -- "/rec" --> R
  C -- "text blocks" --> N
  C -- "SPARQL Query and Update" --> F
  R -- "SPARQL Query only" --> F
  C -- "entity search, SPARQL" --> W
  C -- "SPARQL" --> B
```
```mermaid
flowchart LR
  COL["Collection<br/>skos:ConceptScheme"]
  CON["Term<br/>skos:Concept"]
  CON2["Other term<br/>skos:Concept"]
  OCC["Mention<br/>vox:TermOccurrence"]
  PAGE["Captured page<br/>schema:WebPage"]
  MAP["Link decision<br/>vox:ConceptMapping"]
  EXT["External entity<br/>Wikidata, DBpedia"]
  ST["Statement about a relation<br/>rdf:Statement"]
  RULE["Rule<br/>vox:Rule"]
  OWN["Owner (pseudonym)<br/>schema:Person"]
  CON -- "skos:inScheme" --> COL
  CON -- "skos:broader / narrower / related" --> CON2
  OCC -- "vox:denotes" --> CON
  OCC -- "vox:occursIn<br/>prov:wasDerivedFrom" --> PAGE
  MAP -- "vox:mappingSubject" --> CON
  MAP -- "vox:mappingTarget" --> EXT
  MAP -- "prov:wasAttributedTo" --> OWN
  CON -- "skos:exactMatch<br/>(only if confirmed)" --> EXT
  ST -- "rdf:subject, rdf:object" --> CON
  ST -- "vox:inferredBy" --> RULE
  COL -- "dcterms:creator" --> OWN
```
