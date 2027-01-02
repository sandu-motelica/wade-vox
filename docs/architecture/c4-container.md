# C4 level 2 — Containers

```mermaid
C4Container
  title VoX — Containers

  Person(student, "Student or researcher")

  Container_Boundary(vox, "VoX") {
    Container(ext, "Browser extension", "JavaScript, Manifest V3", "Captures the active page or selection after an explicit click")
    Container(web, "Dashboard", "TypeScript, React, Vite", "Collections, term review, mapping editor, graph, recommendations")
    Container(proxy, "Reverse proxy", "Caddy", "In a deployment: HTTPS, the dashboard's files, the only public ports")
    Container(core, "Core API", "C# / ASP.NET Core 10, dotNetRDF", "The only writer to the graph. Validates with SHACL, mints URIs, orchestrates")
    Container(nlp, "NLP service", "Python, FastAPI, spaCy", "Language detection, lemmatization, candidate term extraction. Stateless")
    Container(rec, "Recommendation service", "C# / ASP.NET Core Minimal API", "Content, profile and behaviour scoring. Read-only on the graph")
    ContainerDb(fuseki, "Triple store", "Apache Jena Fuseki 6.1.0, TDB2", "Source of truth for all domain data. One named graph per collection")
  }

  System_Ext(wikidata, "Wikidata")
  System_Ext(dbpedia, "DBpedia")

  Rel(student, ext, "Clicks Extract")
  Rel(student, web, "Reviews and manages")
  Rel(ext, proxy, "REST", "HTTPS")
  Rel(web, proxy, "REST", "HTTPS")
  Rel(proxy, core, "/api, /id, /vocab, /health", "HTTP, internal network")
  Rel(proxy, rec, "/rec, same token", "HTTP, internal network")
  Rel(core, nlp, "POST /api/v1/extract", "HTTP, internal network")
  Rel(core, fuseki, "SPARQL Query and Update", "HTTP, internal network")
  Rel(rec, fuseki, "SPARQL Query only", "HTTP, internal network")
  Rel(core, wikidata, "Entity search, SPARQL", "HTTPS")
  Rel(core, dbpedia, "SPARQL", "HTTPS")
```

## Why these boundaries

**One writer.** Only the Core API is configured with the SPARQL Update endpoint. The
recommendation service is given the query endpoint and nothing else, so "read-only" is
a property of its configuration rather than a rule someone has to remember. This is
stronger than a missing setting: `FusekiReadOptions` has no update or
graph-store property at all, and no code path that could use one. The service has
nowhere to write to.

**The dashboard calls the recommender directly, not through the Core API.** With the
Core API as a proxy, the services would not be independently deployable — the
recommender would be unreachable whenever the Core API was down, and the Core API would need to know its
address, its contract and its failure modes. Both services verify the same token, so
the browser can hold one credential and talk to each of them. The Core API does not
call the recommendation service at all, in either direction.

**The recommender is a separate container, not a module.** The course requires a
micro-service providing content-based recommendations from tags, profile and
behaviour. Keeping it separate also keeps its scoring honest: it can only use what it
can query, which is the graph.

**The NLP service is stateless.** It takes text and returns terms. It has no database,
no user concept and no write access, so a bug there cannot corrupt the vocabulary.

**Fuseki is never public.** Its port is published on loopback only during development.
In a deployment only the proxy has public ports, and it shares a network with the two APIs
but not with Fuseki or the NLP service, so a mistake in its configuration cannot expose the
SPARQL Update endpoint.

**The proxy decides who the client is.** The Core API limits requests by client address,
which behind a proxy arrives in `X-Forwarded-For`. It accepts that header only from the
proxy's fixed address; from anyone else it is ignored, because a caller who could choose
their own address could avoid the limit.

## Responsibilities

| Container | Main responsibilities |
|---|---|
| Triple store | Persistent RDF storage. The 34 queries and 4 inference rules are files under `semantic/`, included in the Core API image |
| Semantic loader | Runs once at every start: loads the ontology and the public taxonomy, and in development the demo collection. The APIs start only after it succeeds |
| Core API | Authentication, collections, terms, extraction, entity linking, export, publication, reasoning, profiles and rate limiting |
| NLP service | Language detection and term extraction with spaCy models for English and Romanian. It has no published port, no credentials and no address for the store |
| Browser extension | Captures the page or the selection, shows the extracted terms and saves the chosen ones. Interface in English and Romanian |
| Dashboard | Collections, term review, entity linking, relations between terms, knowledge graph, sharing, reasoning, recommendations and profile. Interface in English and Romanian |
| Recommendation service | Ranks concepts by content, profile and behavior, and explains each score |

During development the dashboard runs through Vite, whose proxy maps the same paths. In a deployment it is built into the `web` image and served by Caddy. See [Deploying VoX](../deployment.md).

## Publication boundary

The authorization boundary below answers "which graphs may this caller read". There is
a second, independent question: "which graphs may *anyone* read".

A collection is published by an explicit owner decision, recorded as a
`vox:visibility` statement in the **catalog graph**, beside the ownership edge — never
in the collection's own graph. A collection must not be able to assert that it is
public, because that assertion is the fact publication is decided on.

The `/id/` routes (`/id/{name}`, `/id/concept/{id}` and `/id/collection/{id}`) are the
only anonymous way to read vocabulary data; `/vocab` serves the ontology itself. All of
them are outside `/api/v1/` deliberately: these URLs are identifiers that appear inside
published RDF and are meant to stay valid as long as the data does, and a versioned
identifier stops resolving when the version changes.

What they disclose is constrained three times over, each layer independently sufficient:

1. **Scope** — the dataset contains only the graphs of published collections.
2. **Query** — `q22-public-concept-description` and `q24-public-collection-description`
   are CONSTRUCTs with an allow-list of predicates, so a triple nobody listed cannot
   escape even from a graph in scope. The owner's export uses a separate query,
   `q10-export-collection`, which also carries the captured pages and is never public.
3. **Record shape** — `PublicResource`, used for concept pages, has no field for an owner,
   an interaction or a preference, so there is nothing for a renderer to print by accident.

Withdrawal deletes the visibility statement. The URL stops resolving; the data is
untouched, and the owner still sees all of it.

## Reasoning boundary

Entailments are materialized **into one named graph at a time**, by the Core API,
through SPARQL CONSTRUCT rules read from `semantic/rules/`.

There is no Fuseki dataset reasoner in the stack, and that is a security decision
rather than a performance one. A dataset-level reasoner operates over the union default
graph, so it could entail a triple inside one user's collection from another user's
data — making inference a disclosure channel between accounts, underneath the
authorization boundary that the rest of this document describes. Reasoning per graph
cannot do that, because a rule never sees two users' data at once.

Every inferred triple is accompanied by a reified `rdf:Statement` carrying
`vox:inferredBy` and `prov:generatedAtTime`. That is what lets the graph view draw a
derived edge differently from an asserted one: an inference indistinguishable from an
assertion is an inference nobody can audit.

## Authorization boundary

Each collection lives in its own RDF named graph. The Core API restricts a request's
reads to the graphs the caller owns by naming them as the SPARQL protocol's
`default-graph-uri` parameters — so the dataset a query runs against *is* the set of
graphs that caller may read. The store's union default graph, which merges every
user's data, is never used for authorization.

The NLP service is not affected, because it never sees the graph: it
receives text blocks and returns terms.

The recommendation service resolves the caller's collections the same way, from the same
`q11` query, and reads them only as evidence of interest. Every candidate comes from a
shared public taxonomy that belongs to no user — never from the union of every graph in
the store. This is tested by `A_saved_term_brings_new_neighbours_to_its_owner_only`.

The two services differ deliberately in where they get the owner IRI. The Core API
looks it up in the account record; the recommender trusts the signed `vox:owner` claim
in the token. The account record sits in the accounts graph beside password hashes, and
a read-only recommender has no business reading that graph for any reason. The
signature is what makes the claim trustworthy.

### Authentication and isolation

These are two separate mechanisms:

| | Question | Mechanism |
|---|---|---|
| **Authentication** | *Who is calling?* | A bearer token signed by the Core API, issued after verifying a password with PBKDF2-HMAC-SHA256 |
| **Authorization** | *What may that identity read?* | Named-graph scoping through `default-graph-uri` |

A resource that the caller may not see returns the same `404` as one that does not exist.

### Where credentials live

Accounts are stored in a dedicated named graph, `…/graph/accounts`, with its own
SHACL shape (`voxsh:AccountShape`). That graph is never part of any caller's read
scope, and it cannot become one: a scope is built from the collections a user owns,
so there is no request that names it and no user-influenced query that reads it.

A second shape, `voxsh:NoCredentialsOnAPersonShape`, refuses a password hash on a
`schema:Person` — the resource that *does* live in a readable graph. The separation is
therefore enforced by the model, not only by the code that writes it.

```
graph/accounts          vox:Account  →  hash, salt, iterations, vox:ownedBy
   (never readable)                                    │
                                                       ↓
graph/catalog           schema:Person ─ owns ─→ collections
   (scope resolution)                              │
                                                   ↓
graph/collection-…      skos:ConceptScheme, concepts, occurrences, mappings
   (the user's scope)
```
