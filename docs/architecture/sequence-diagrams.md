# Sequence diagrams

The order of the calls in the four main flows. The parts are described in [containers](c4-container.md) and [components](c4-component.md).

## 1. Extract terms and save them

```mermaid
sequenceDiagram
  actor U as User
  participant X as Extension
  participant C as Core API
  participant N as NLP service
  participant F as Fuseki

  U->>X: Extract from this page
  X->>X: read the page or the selection
  X->>C: POST /api/v1/extract (HTML)
  C->>C: parse without running scripts, keep the content
  C->>N: POST /api/v1/extract (text blocks)
  N-->>C: language, terms, scores, contexts
  C-->>X: proposed terms (nothing is stored)
  U->>X: choose terms, Save
  X->>C: POST /api/v1/collections/{id}/terms
  C->>F: is this collection the caller's?
  F-->>C: yes, and its named graph
  C->>C: build RDF, validate with SHACL
  alt valid
    C->>F: SPARQL Update
    C-->>X: 201, number of triples
  else not valid
    C-->>X: 422, the broken constraints (nothing is stored)
  end
```

## 2. Link a term to an external entity

```mermaid
sequenceDiagram
  actor U as User
  participant D as Dashboard
  participant C as Core API
  participant F as Fuseki
  participant W as Wikidata
  participant B as DBpedia

  U->>D: Link
  D->>C: GET .../concepts/{id}/candidates
  C->>F: labels, other terms, earlier decisions
  par at most 8 seconds in total
    C->>W: entity search
    W-->>C: candidates
  and
    C->>B: SPARQL over labels
    B-->>C: candidates, or no answer
  end
  C->>C: score with the collection as context
  C-->>D: ranked candidates, state of each source
  U->>D: Confirm
  D->>C: POST .../concepts/{id}/mappings
  C->>C: validate with SHACL
  C->>F: vox:ConceptMapping + skos:exactMatch
  C-->>D: 200
```

## 3. Publish a collection and open it

```mermaid
sequenceDiagram
  actor O as Owner
  actor V as Visitor
  participant C as Core API
  participant F as Fuseki

  O->>C: PUT .../visibility (public)
  C->>F: vox:visibility in the catalog graph
  C-->>O: public link
  V->>C: GET /id/concept-... (Accept: text/html or an RDF type)
  C->>F: which collections are published?
  F-->>C: their named graphs
  C->>F: q22 CONSTRUCT, only on those graphs
  alt found
    C-->>V: 200, HTML + RDFa or RDF
  else private or unknown
    C-->>V: 404, the same answer for both
  end
```

## 4. Recommend concepts

```mermaid
sequenceDiagram
  actor U as User
  participant D as Dashboard
  participant R as Recommendation API
  participant F as Fuseki

  U->>D: Recommendations
  D->>R: GET /api/v1/recommendations (same token)
  R->>R: verify the token, read the owner
  R->>F: q11 the user's collections
  R->>F: q14 known concepts, q16 interests, q17 actions
  F-->>R: evidence
  R->>F: q07 candidates from the public taxonomy
  R->>F: q15 features
  F-->>R: candidates and features
  R->>R: content, profile and behaviour scores
  R-->>D: ranked list, with every part of each score
```
