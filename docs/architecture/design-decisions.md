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
| DBpedia on [QLever](https://qlever.dev/dbpedia) | Answered in about 0.2 s, with descriptions | Second source |
| DBpedia's own SPARQL endpoint | Answered in 0.2 to 20 s, sometimes with an error, and without descriptions | Fallback for QLever |
| DBpedia Lookup | Never answered | Not used |

QLever is a public SPARQL service of the University of Freiburg that loads the DBpedia data. The resources have the same `http://dbpedia.org/resource/` identifiers, so the stored links do not depend on which endpoint answered. The service promises no availability and limits the query time of each client, and its copy can be older than DBpedia's own. This is why DBpedia's endpoint stays as the fallback.

`DBpediaAdapter` waits at most 3 seconds for QLever, then asks DBpedia's endpoint up to twice, and caches answers for 24 hours. The ranking shown to a user waits at most 8 seconds for both sources. A source that does not answer is reported as unavailable, never as "no candidates found".

The adapter asks QLever for XML results and DBpedia's endpoint for JSON, because dotNetRDF rejects the other format of each: QLever adds a `meta` member to its JSON, and DBpedia's XML puts both `xml:lang` and a datatype on a literal.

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

The language of a description is compared with `LANG(?abstract) = "en"`. With `LANGMATCHES`, QLever timed out; with `=`, it answers in about 0.2 seconds. The query also leaves out redirects such as `Linked_Data`, which QLever returns next to the entity they point to.

`QueryShapeTests` keeps the slow forms from returning.

## A person confirms every mapping

Searching Wikidata for "knowledge graph" returns the Google product before the general concept. Scoring a label match above an alias match corrects the order:

| Score | Entity | Match |
|---:|---|---|
| 0.90 | [Q33002955](https://www.wikidata.org/entity/Q33002955), knowledge graph | Label |
| 0.78 | [Q33003557](https://www.wikidata.org/entity/Q33003557), knowledge graph embedding | Label |
| 0.77 | [Q109613893](https://www.wikidata.org/entity/Q109613893), knowledge graph of science | Label |
| 0.63 | [Q648625](https://www.wikidata.org/entity/Q648625), Google Knowledge Graph | Alias |

The scores are still close, so VoX never accepts a candidate automatically. `skos:exactMatch` is written only after a user confirms a candidate or enters an IRI.

A term has at most one link in each of Wikidata, DBpedia and Schema.org. `skos:exactMatch` is transitive, so two Wikidata entities on one term would be declared the same as each other. The API refuses the second one with `409`. Other vocabularies have no limit.

A link can be undone without leaving traces. A confirmed entity gives the term its name and description, if they are new to it, and the `vox:ConceptMapping` repeats them under the same property (`skos:altLabel`, `skos:definition`). Removing the mapping removes them from the term too, unless another mapping repeats them. Texts the term already had are noted on the mapping as `rdfs:label` and `dcterms:description`, and stay.

## Use of external data

- Wikidata data is CC0, so identifiers, labels and descriptions can be stored.
- DBpedia abstracts are CC BY-SA. VoX keeps only short quotations, together with the address of the source.
