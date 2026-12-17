# P1 spike: external knowledge sources

**Date of measurement:** 2026-12-17
**Purpose:** decide whether Wikidata and DBpedia can be relied on for entity linking
(requirement V04) before the extension and dashboard are built on top of them.

All numbers below were measured against the live public endpoints from the
development machine. Nothing here is estimated.

## Summary

| Source | Verdict | Consequence for the design |
|---|---|---|
| Wikidata Search API (`wbsearchentities`) | Reliable, fast | Primary candidate generator |
| Wikidata Query Service (SPARQL) | Reliable | Used to enrich a confirmed mapping |
| DBpedia SPARQL endpoint | Works, but intermittent | Secondary source; required cache + retry + explicit outage reporting |
| DBpedia Lookup (`lookup.dbpedia.org`) | Did not respond at all | **Not used.** The SPARQL endpoint is used instead |

## Wikidata

The search API answered every request. Response time through the Core API adapter,
measured end to end on the `/api/v1/candidates` endpoint:

```
Wikidata  available=True  candidates=5  elapsed=429ms  cache=False
```

Verified identifiers (queried live, labels copied from the response — none invented):

| QID | Label | Description |
|---|---|---|
| Q54837 | Semantic Web | extension of the Web to facilitate data exchange |
| Q54872 | Resource Description Framework | data model for describing resources on the Web |
| Q33002955 | knowledge graph | information repository structured as a graph of entities and relationships |
| Q648625 | Google Knowledge Graph | knowledge base used by Google to enhance its search engine's results |

These are the identifiers used in `semantic/seed/demo-collection.ttl`.

### The disambiguation problem is real, not hypothetical

Searching Wikidata for `knowledge graph` returns **Google Knowledge Graph (Q648625)
before** the general notion (Q33002955), because the query matches an alias of the
Google entity. A system that accepted the first hit would link the user's term to a
Google product.

The scoring in `WikidataAdapter.ScoreCandidate` is what separates them. Measured
output of the live endpoint:

| Rank | Score | Entity | Why |
|---|---|---|---|
| 1 | 0.9000 | Q33002955 knowledge graph | label match, lexical similarity 1.00 |
| 2 | 0.7800 | Q33003557 knowledge graph embedding | label match, similarity 0.60 |
| 3 | 0.7673 | Q109613893 knowledge graph of science | label match, similarity 0.58 |
| 4 | 0.6250 | Q648625 Google Knowledge Graph | **alias** match, similarity 0.68 |

Weighting a label match above an alias match is what demotes the Google entity. Even
so, four candidates score within 0.28 of each other, which is why a candidate is
never auto-confirmed: `vox:mappingStatus` starts at `vox:Candidate` and carries no
SKOS mapping relation until a user confirms it.

## DBpedia

### Availability

The endpoint answers, but not dependably. Measured over the session:

* A simple indexed query (`?s rdfs:label "Semantic Web"@en`) succeeded, but typically
  only on the second or third attempt; failed attempts hung until the client timeout.
* `curl -o /dev/null -w '%{http_code}'` reported `000` (no response) at 21 s on
  roughly half of the attempts.
* `lookup.dbpedia.org/api/search` returned nothing on every attempt, at 21 s.

Design consequences, all implemented in `DBpediaAdapter`:

* 10 s request timeout, so a user request is never held open by a slow third party;
* 3 attempts with backoff — 2 was not enough and produced false "unavailable" reports;
* a 24 h response cache, so a term that resolved once keeps working during an outage;
* an explicit `SourceAvailable = false` result with the reason, which the API surfaces
  per source. The UI shows "DBpedia unavailable", never "no candidates found".

Measured through the API during an outage:

```
DBpedia  available=False  candidates=0  elapsed=31557ms
         err=DBpedia SPARQL endpoint unavailable after 3 attempts:
             The request was canceled due to the configured HttpClient.Timeout of 10 seconds elapsing.
```

### Query shape mattered more than availability

The first version of the candidate query filtered case-insensitively over an unbound
label:

```sparql
?resource rdfs:label ?label .
FILTER(LCASE(STR(?label)) = LCASE(STR(?term)))
```

This asks DBpedia to scan every `rdfs:label` in the dataset. It **never** completed
within the timeout, on any attempt — which, from the outside, was indistinguishable
from the endpoint being down.

Binding the label through `VALUES` lets the endpoint use its literal index:

```sparql
VALUES ?label { "Linked Data"@en "Linked data"@en "linked data"@en }
?resource rdfs:label ?label .
```

The same lookup then returned on the first attempt. Because DBpedia keeps labels in
their natural case (`Linked data`, not `Linked Data`), a small bounded set of case
variants is offered instead of a case-insensitive scan.

`QueryShapeTests` asserts that the generated query contains `VALUES ?label` and does
**not** contain `LCASE(STR(?label))`, so this regression cannot return silently while
being misread as an outage.

### Verified DBpedia facts

| Resource | Finding |
|---|---|
| `dbr:Linked_data` | exists; English label is "Linked data"; typed `dbo:AcademicSubject` |
| `dbr:Linked_data` | has **no** English `dbo:abstract` — the empty abstract in query results is correct data, not a bug |
| `dbr:Semantic_Web` | exists, resolves from an exact English label match |

The uneven abstract coverage is why `vox:mappingExplanation` must work without a
description, and why the scoring renormalises its weights when the description signal
is missing rather than scoring the candidate as if the description disagreed.

## Licensing consequences

* Wikidata data is CC0, so QIDs, labels and descriptions can be stored freely.
* DBpedia abstracts are CC BY-SA. VoX stores them only as short quotations (≤280
  characters) next to the source URI, and never presents them as its own content.
  See `DATA-LICENSE.md`.

## Open risk

The public DBpedia endpoint is a shared best-effort service. If it is down during the
live presentation, the demo must still work. Mitigation already in place: the cache,
and Wikidata as an independent source. Mitigation still to do in P2–P5: a recorded
fixture set, clearly labelled as cached, for the offline demo path.
