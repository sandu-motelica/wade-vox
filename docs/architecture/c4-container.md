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
  Rel(web, rec, "GET /api/v1/recommendations", "HTTPS REST, same token")
  Rel(core, nlp, "POST /api/v1/extract", "HTTP, internal network")
  Rel(core, fuseki, "SPARQL Query and Update", "HTTP, internal network")
  Rel(rec, fuseki, "SPARQL Query only", "HTTP, internal network")
  Rel(core, wikidata, "Entity search, SPARQL", "HTTPS")
  Rel(core, dbpedia, "SPARQL", "HTTPS")
```

## Why these boundaries

**One writer.** Only the Core API is configured with the SPARQL Update endpoint. The
recommendation service is given the query endpoint and nothing else, so "read-only" is
a property of its configuration rather than a rule someone has to remember. As built in
P4 this is stronger than a missing setting: `FusekiReadOptions` has no update or
graph-store property at all, and no code path that could use one. The service has
nowhere to write to.

**The dashboard calls the recommender directly, not through the Core API.** An earlier
draft of this diagram had the Core API proxying to it. That would have made the
"independently deployable" requirement untrue in practice — the recommender would be
unreachable whenever the Core API was down, and the Core API would need to know its
address, its contract and its failure modes. Both services verify the same token, so
the browser can hold one credential and talk to each of them. The Core API does not
call the recommendation service at all, in either direction.

**The recommender is a separate container, not a module.** The course requires a
micro-service providing content-based recommendations from tags, profile and
behaviour. Keeping it separate also keeps its scoring honest: it can only use what it
can query, which is the graph.

**The NLP service is stateless.** It takes text and returns terms. It has no database,
no user concept and no write access, so a bug there cannot corrupt the vocabulary.

**Fuseki is never public.** Its port is published on loopback only during development,
and in deployment it is reachable only on the internal Docker network. The SPARQL
Update endpoint is never exposed through the reverse proxy.

## Current state (end of P4)

| Container | State |
|---|---|
| Triple store | Implemented, persistent, SHACL-validated, 10 queries |
| Core API | Implemented for the P2 surface: collections (list and create), concepts, extraction, saving extracted terms, terms, gaps, provenance, export, candidates, health. Every read is graph-scoped |
| NLP service | **Running** (P2): FastAPI + spaCy 3.8.7, `en_core_web_sm` and `ro_core_news_sm` baked into the image. No published port, no credentials, no store address |
| Browser extension | **Implemented** (P2): Chrome Manifest V3, `activeTab` capture of the page or the selection, term review with scores and contexts, save |
| Dashboard | **Implemented** (P3, extended P4): sign-in, collections, term review, mapping review with score breakdowns, and — added in P4 — a recommendations screen with per-signal explanations and save/like/dismiss, and a profile screen for weighted interests. The graph view is still P5 |
| Recommendation service | **Implemented** (P4): its own image, port 8082, read-only configuration, five SPARQL queries (`q11`, `q14`–`q17`), hybrid content + profile + behaviour ranking with published weights, 42 tests |

## Authorization boundary

Added in P2, and worth stating at container level because it constrains every
container above.

Each collection lives in its own RDF named graph. The Core API restricts a request's
reads to the graphs the caller owns by naming them as the SPARQL protocol's
`default-graph-uri` parameters — so the dataset a query runs against *is* the set of
graphs that caller may read. The store's union default graph, which merges every
user's data, is never used for authorization.

The NLP service is unchanged by this because it never sees the graph at all: it
receives text blocks and returns terms.

The recommendation service (P4) resolves its own scope the same way, from the same
`q11` query, and adds one graph the Core API does not: a shared public taxonomy that
every caller may read. An owner with no collections therefore sees exactly that
taxonomy — never the union of every graph in the store. That distinction had to be
tested rather than assumed: an early build bound the owner IRI into the wrong kind of
SPARQL placeholder, leaving `?owner` free, and one user's recommendations silently
included another user's collection. The regression test is
`A_users_candidate_pool_is_their_collections_plus_the_public_taxonomy_only`.

The two services differ deliberately in where they get the owner IRI. The Core API
looks it up in the account record; the recommender trusts the signed `vox:owner` claim
in the token. The account record sits in the accounts graph beside password hashes, and
a read-only recommender has no business reading that graph for any reason. Trusting a
signed claim is not the same as trusting a header — the P2 header had no signature.

### Authentication is not isolation (P3)

These two are easy to conflate and P2 had only the second, so it is worth stating the
difference plainly.

| | What it answers | How | Added |
|---|---|---|---|
| **Authentication** | *Who is calling?* | A bearer token this API signed, issued after verifying a password with PBKDF2-HMAC-SHA256 | P3 |
| **Authorization / isolation** | *What may that identity read?* | Named-graph scoping via `default-graph-uri` | P1, unchanged |

Through P2 the caller sent a pseudonym in an `X-Vox-User` header that the server
believed on sight. Isolation was genuine — a request could not reach a graph it had
not been granted, and no query relied on the union default graph — but it was **not
access control**, because the identity it isolated on was unverified. Anyone could
claim to be anyone.

P3 supplies the missing half and the header is no longer read. What did *not* change
is the authorization mechanism: the same scoping decides what a request sees, and the
same 404-for-everything-you-cannot-see rule applies. That is the point of having built
it in that order — swapping identification for authentication touched the middleware
and the claims lookup, not a single endpoint's authorization logic.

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
