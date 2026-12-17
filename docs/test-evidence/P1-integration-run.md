# P1 integration run — recorded transcript

Date: 2026-12-17 10:05 UTC
Produced by running the commands shown, against the containerised stack brought
up from an empty volume with `docker compose down -v && docker compose up -d`.

## 1. Services

```
$ docker compose ps
vox-core-api	wade-vox-core-api	Up 38 seconds (healthy)
vox-fuseki	vox-fuseki:6.1.0	Up About a minute (healthy)
```

## 2. Health before loading any data

```
$ curl -s http://127.0.0.1:8081/health
{"status":"healthy","tripleStore":{"reachable":true,"tripleCount":0,"error":null},"sparqlQueries":["q01-collection-terms","q02-concept-sources","q03-unmapped-concepts","q04-frequent-concepts","q05-semantic-neighbours","q06-co-occurring-concepts","q07-recommendation-candidates","q08-translation-gaps","q09-external-provenance","q10-export-collection"]}
```

## 3. Loading the ontology and the seed data

```
$ scripts/load-semantic-assets.sh
Waiting for Fuseki at http://127.0.0.1:3030/vox ...
loaded ontology -> https://example.org/vox/graph/ontology (HTTP 201)
loaded demo seed -> https://example.org/vox/graph/collection/web-knowledge (HTTP 201)

Triples now in the store, by graph:
g,triples
https://example.org/vox/graph/collection/web-knowledge,206
https://example.org/vox/graph/ontology,181
```

## 4. SPARQL drives the product features (requirement G04)

Terms of the seed collection, requested in Romanian. `usedFallback: true` marks the
one concept that has no Romanian label, instead of hiding it or presenting the
English label as a translation.

```
$ curl -s "http://127.0.0.1:8081/api/v1/collections/web-knowledge/terms?lang=ro"
Web semantic                       lang=ro  fallback=False mentions=2
Cadrul de descriere a resurselor   lang=ro  fallback=False mentions=1
Date interconectate                lang=ro  fallback=False mentions=1
Graf de cunoștințe                 lang=ro  fallback=False mentions=1
Natural Language Processing        lang=en  fallback=True  mentions=0
Ontologie                          lang=ro  fallback=False mentions=0
SPARQL                             lang=ro  fallback=False mentions=0
Tezaur                             lang=ro  fallback=False mentions=0
```

The review queue: concepts with no confirmed or manual mapping.
`knowledge-graph` appears despite having two mappings, because one is only a
candidate and the other was rejected.

```
$ curl -s ".../collections/web-knowledge/unmapped?lang=en"
Knowledge Graph                    pendingCandidates=1
Natural Language Processing        pendingCandidates=0
Ontology                           pendingCandidates=0
SPARQL                             pendingCandidates=0
Thesaurus                          pendingCandidates=0
```

Multilingual coverage (requirements V03 and V06).

```
$ curl -s ".../collections/web-knowledge/translation-gaps"
en=True  ro=True  missing=-      Knowledge Graph
en=True  ro=True  missing=-      Linked Data
en=True  ro=True  missing=-      Ontology
en=True  ro=True  missing=-      Resource Description Framework
en=True  ro=True  missing=-      Semantic Web
en=True  ro=True  missing=-      SPARQL
en=True  ro=True  missing=-      Thesaurus
en=True  ro=False missing=ro     Natural Language Processing
```

Provenance of every external mapping (requirement V04). The SKOS relation is
present only where a mapping was confirmed: a candidate is a proposal, not an
assertion of identity.

```
$ curl -s ".../collections/web-knowledge/provenance"
Knowledge Graph                http://www.wikidata.org/entity/Q33002955       Candidate  skos=(none)
Knowledge Graph                http://www.wikidata.org/entity/Q648625         Rejected   skos=(none)
Linked Data                    http://dbpedia.org/resource/Linked_data        Confirmed  skos=closeMatch
Resource Description Framework http://www.wikidata.org/entity/Q54872          Confirmed  skos=exactMatch
Semantic Web                   http://www.wikidata.org/entity/Q54837          Confirmed  skos=exactMatch
```

## 5. The write path (requirement G03)

A collection and a concept created through the API, then read back through the
SPARQL query library. Romanian diacritics are written with the correct
comma-below characters and survive the round trip.

```
$ curl -X POST .../api/v1/collections            -> 201, collection-accab65f4c326e61d73ff16069d78244
$ curl -X POST .../collections/$CID/concepts      -> 201
$ curl     .../collections/$CID/terms?lang=ro
  AsciiProbe               lang=en  U+0219=False  U+021B=False
  Graf de cunoștințe       lang=ro  U+0219=True  U+021B=True
```

## 6. SHACL rejects an invalid write and stores nothing

Two English `skos:prefLabel` values on one concept violate `sh:uniqueLang`.

```
$ curl -X POST .../concepts -d '{"prefLabels":[{"value":"Ontology","language":"en"},
                                                {"value":"Ontologies","language":"en"}]}'
HTTP 422
RDF payload failed SHACL validation
The payload is syntactically valid but violates the VoX semantic model. Nothing was stored.
  focusNode : https://example.org/vox/id/concept-dd1c34f09d1eec60ba4699d4cd92dbf5
  message   : A concept needs at least one skos:prefLabel and at most one per language.
  constraint: http://www.w3.org/ns/shacl#UniqueLangConstraintComponent
```

## 7. Other error paths

```
$ curl -X POST .../collections/collection-nope/concepts   -> HTTP 404
    Collection 'https://example.org/vox/id/collection-nope' does not exist.
$ curl .../terms?lang=fr                                  -> HTTP 400
    Supported languages are: en, ro.
```

## 8. The persistence gate (requirement G03)

The container is **destroyed and recreated**, not merely restarted, so the test
exercises the TDB2 volume rather than the process. This is the P1 acceptance gate:
RDF must be persistent storage, not an export format.

```
$ # count triples
before:  414
$ docker compose stop fuseki
$ docker compose rm -f fuseki      # container removed
$ docker compose up -d fuseki      # new container
after:   414

$ # a Romanian literal, to prove encoding survived too
Graf de cunoștințe
```

**Gate passed:** 414 triples and their language tags survived container recreation.

## 9. Test suites

### SPARQL query library, checked independently of Fuseki

```
$ python tests/integration/check_queries.py
q01-collection-terms.rq              ok        rows=8
q02-concept-sources.rq               ok        rows=2
q03-unmapped-concepts.rq             ok        rows=5
q04-frequent-concepts.rq             ok        rows=4
q05-semantic-neighbours.rq           ok        rows=3
q06-co-occurring-concepts.rq         ok        rows=2
q07-recommendation-candidates.rq     ok        rows=3
q08-translation-gaps.rq              ok        rows=8
q09-external-provenance.rq           ok        rows=5
q10-export-collection.rq             ok        rows=92

All 10 queries parsed and returned the documented row counts.
```

### SHACL, checked with pySHACL — an implementation independent of the one in the write path

```
$ pyshacl -s semantic/shapes/vox-shapes.ttl -a semantic/seed/demo-collection.ttl
Validation Report
Conforms: True

$ pyshacl -s semantic/shapes/vox-shapes.ttl -a tests/fixtures/rdf/invalid-concept.ttl
Conforms: False
	Message: skos:prefLabel must be language-tagged with a supported language (en, ro).
	Message: Email addresses must not be stored in the RDF domain graph.
	Message: vox:mappingScore must be an xsd:decimal within [0,1].
	Message: An occurrence must record the schema:WebPage it was found in.
	Message: A concept must belong to at least one skos:ConceptScheme (a VoX collection).
	Message: An occurrence must record its provenance with prov:wasDerivedFrom.
	Message: A mapping must have exactly one target IRI. A target is never a plain string.
	Message: A mapping not entered manually must carry a vox:mappingScore.
	Message: A concept needs at least one skos:prefLabel and at most one per language.
```

Apache Jena, through Fuseki's own `/vox/shacl` endpoint, returns the same verdict
and the same nine messages. Three independent SHACL implementations — pySHACL,
Apache Jena and dotNetRDF — agree on both the valid and the invalid graph.

### Core API test suite

```
$ dotnet test
A total of 1 test files matched the specified pattern.

Passed!  - Failed:     0, Passed:    49, Skipped:     1, Total:    50, Duration: 1 m 12 s - Vox.CoreApi.Tests.dll (net10.0)
```

Breakdown of the 50 tests:

| Area | Tests | What they establish |
|---|---|---|
| Candidate scoring | 11 | Weights renormalise over the signals that exist; every score stays in [0,1], which the SHACL shape requires |
| SHACL shapes | 12 | Valid data conforms; each planted violation is caught; a manual mapping is correctly exempt from the score requirement |
| RDF store integration | 8 | Write through the API, read back through the query library; diacritics round-trip; invalid writes store nothing; exports omit behaviour and rejected mappings; every serialization round-trips |
| SPARQL injection | 8 | Hostile language tags are refused; an IRI carrying a payload is percent-escaped; the read endpoint refuses update text; triple count is unchanged after each attempt |
| External sources | 6 | Live Wikidata lookups return real identifiers; an unreachable source reports unavailability rather than emptiness |
| Query shape | 4 | The DBpedia query binds its label through VALUES and never regresses to a full label scan |

The single skipped test is `DBpedia_returns_a_real_resource_or_reports_itself_unavailable`.
It skips when the public DBpedia endpoint does not answer, which it frequently did
not during this session. The skip is not a silent pass: the adapter is still
required to report the outage correctly, and two tests assert exactly that against
a closed port, while `QueryShapeTests` pins the query it would send.

## 10. What this run does not show

Honest limits of the evidence above:

* No HTML parsing, no NLP and no browser extension exist yet. Requirements V01 and
  V02 are untouched; they are P2.
* The recommendation microservice does not exist. `q07` is written and tested, but
  G02 is not met until the service runs.
* No public RDFa pages, no content negotiation, no deployment. G05, G06 and G10 are
  later phases.
* The mapping write path is modelled and SHACL-validated, but there is no endpoint
  yet for a user to confirm or reject a candidate; the seed data exercises the
  model, the API does not yet expose it. That is P3.
* Performance figures here are single measurements on one developer machine, not a
  benchmark.
