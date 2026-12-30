# Design decisions

The main technical choices about RDF storage and external knowledge sources, with the measurements behind them. The measurements were made on 17 December 2026.

## Fuseki built from the Apache distribution

The triple store is Apache Jena Fuseki 6.1.0 with TDB2. `infra/fuseki/Dockerfile` downloads the official archive and verifies its SHA-512 checksum.

Two community images were considered and rejected:

| Image | Reason |
|---|---|
| `stain/jena-fuseki` | Not updated since July 2024 |
| `secoresearch/fuseki` | Uses the older TDB1 storage, a fixed dataset name and extra third-party code |

## Every triple belongs to a named graph

The dataset uses `tdb2:unionDefaultGraph`, so an unscoped query sees all named graphs merged. This has two consequences:

- **Data written to the default graph is invisible to queries.** The first seed load returned HTTP 200, but its 206 triples did not appear in the results. All data is therefore loaded into named graphs.
- **An unscoped query would mix the data of all users.** Each collection has its own graph, and every query names the graphs that the caller may read.

[Containers](c4-container.md#authorization-boundary) describes how this becomes the authorization boundary.

RDF is persistent storage, not an export format. Data survived removing and recreating the Fuseki container, and CI repeats this check.

## SHACL validation before storing data

The Core API validates new vocabulary data, mappings and profiles before storing them. If the graph does not conform, nothing is written and the API returns `422` with the violated constraints.

The shapes were checked with three independent implementations: pySHACL, Apache Jena and dotNetRDF. All three accept the demo data and reject the deliberately invalid file `tests/fixtures/rdf/invalid-concept.ttl`.

## Wikidata as the main source, DBpedia as the second

| Source | Observed behavior | Use |
|---|---|---|
| Wikidata search API | Answered every request, in about 0.4 s | Main source of candidates |
| DBpedia SPARQL endpoint | About half of the requests timed out | Second source, with retries and a cache |
| DBpedia Lookup | Never answered | Not used |

`DBpediaAdapter` limits each request to 10 seconds, tries up to three times and caches answers for 24 hours. The ranking shown to a user waits at most 8 seconds for both sources. A source that does not answer is reported as unavailable, never as "no candidates found".

The adapter asks DBpedia for JSON results. Its XML results put both `xml:lang` and a datatype on a literal, which dotNetRDF rejects.

### DBpedia query shape

The first query compared labels without case sensitivity:

```sparql
?resource rdfs:label ?label .
FILTER(LCASE(STR(?label)) = LCASE(STR(?term)))
```

This makes DBpedia scan every label it holds, and it never finished. The current query offers a few spellings through `VALUES`, so the endpoint can use its index:

```sparql
VALUES ?label { "Linked Data"@en "Linked data"@en "linked data"@en }
?resource rdfs:label ?label .
```

`QueryShapeTests` keeps the old form from returning.

## A person confirms every mapping

Searching Wikidata for "knowledge graph" returns the Google product before the general concept. Scoring a label match above an alias match corrects the order:

| Score | Entity | Match |
|---:|---|---|
| 0.90 | [Q33002955](https://www.wikidata.org/entity/Q33002955), knowledge graph | Label |
| 0.78 | [Q33003557](https://www.wikidata.org/entity/Q33003557), knowledge graph embedding | Label |
| 0.77 | [Q109613893](https://www.wikidata.org/entity/Q109613893), knowledge graph of science | Label |
| 0.63 | [Q648625](https://www.wikidata.org/entity/Q648625), Google Knowledge Graph | Alias |

The scores are still close, so VoX never accepts a candidate automatically. `skos:exactMatch` is written only after a user confirms a candidate or enters an IRI.

## Use of external data

- Wikidata data is CC0, so identifiers, labels and descriptions can be stored.
- DBpedia abstracts are CC BY-SA. VoX keeps only short quotations, together with the address of the source.
