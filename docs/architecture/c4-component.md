# C4 level 3: Components

The main parts inside the two REST services. An arrow means "uses". The containers around them are in [C4 level 2](c4-container.md), and the order of the calls is in the [sequence diagrams](sequence-diagrams.md).

## Core API

```mermaid
flowchart TB
  subgraph core["Core API (ASP.NET Core)"]
    direction TB
    EP["Endpoints<br/>auth, collections, extraction, terms,<br/>linking, relations, profile, sharing, /id, /vocab"]
    SEC["Security<br/>RequestUser, TokenService, AccountStore,<br/>CollectionCatalog, SignInThrottle"]
    EXT["Extraction<br/>HtmlDocumentParser, ExtractionService, NlpClient"]
    LINK["Linking<br/>DisambiguationService, MappingService,<br/>RelationService, PublicConceptService"]
    ADAPT["External adapters<br/>WikidataAdapter, WikidataRelations, DBpediaAdapter"]
    WRITE["Writing<br/>VocabularyWriteService, ProfileStore"]
    LD["Linked Data<br/>SharingService, PublicResourceService,<br/>HTML + RDFa renderers"]
    REASON["Reasoning<br/>InferenceService, InferenceMaintenanceWorker"]
    SHACL["ShaclValidator"]
    STORE["FusekiRdfStore + SparqlQueryLibrary"]
  end
  NLP["NLP service"]
  FUSEKI[("Apache Jena Fuseki")]
  WD["Wikidata, DBpedia"]
  FILES["semantic/<br/>queries, rules, shapes"]

  EP --> SEC & EXT & LINK & WRITE & LD & REASON
  EXT --> NLP
  LINK --> ADAPT --> WD
  EXT & LINK & WRITE & SEC --> SHACL
  SEC & EXT & LINK & WRITE & LD & REASON --> STORE
  STORE --> FUSEKI
  STORE & SHACL & REASON -. read at start .-> FILES
```

| Component | Responsibility |
|---|---|
| Endpoints | HTTP only: read the request, find out who the caller is, call a service, choose the status code |
| Security | Accounts, tokens, and the list of named graphs the caller may read (`GraphScope`) |
| Extraction | Cleans the captured HTML, calls the NLP service, and saves the terms the user kept |
| Linking | Ranks candidate entities, records the user's decisions, and manages relations between terms |
| External adapters | One class per knowledge source, with timeouts and a cache |
| Writing | Collections, concepts and profiles as RDF |
| Linked Data | Publishing, content negotiation, and the HTML pages with RDFa |
| Reasoning | Runs the four rules for one collection graph and keeps the results up to date |
| ShaclValidator | Checks a graph before it is stored |
| FusekiRdfStore | The only class that talks to the triple store. Every read needs a `GraphScope` |

## Recommendation API

```mermaid
flowchart LR
  subgraph rec["Recommendation API (ASP.NET Core)"]
    EP["RecommendationEndpoints"] --> SVC["RecommendationService"]
    SVC --> SCOPE["ScopeResolver"]
    SVC --> RANK["HybridRanker"]
    RANK --> S1["ContentScorer"] & S2["ProfileScorer"] & S3["BehaviourScorer"]
    S1 & S2 & S3 --> IDX["FeatureIndex"]
    SCOPE & SVC --> STORE["ReadOnlyRdfStore"]
  end
  STORE -- "SPARQL Query only" --> FUSEKI[("Apache Jena Fuseki")]
```

`ReadOnlyRdfStore` has no method that writes, and the service is not configured with the address of the update endpoint. The ranking itself (`HybridRanker` and the scorers) does no input or output, so it is tested without a store. The [recommendation method](recommendation-method.md) explains the scores.

## NLP service

A small pipeline of functions in `services/nlp/app/`: `language.py` detects the language, `terms.py` finds candidate terms with spaCy, `scoring.py` computes the score from six signals, and `pipeline.py` puts them together behind one endpoint in `main.py`. It keeps no state.
