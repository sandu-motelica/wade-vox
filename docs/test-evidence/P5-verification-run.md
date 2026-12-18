# P5 verification run — Linked Data, SHACL and semantic reasoning

Recorded 2026-12-17 against the running stack (`docker compose`: Fuseki, NLP, Core
API on 8081, Recommendation API on 8082), dashboard built from `apps/web`.

Every figure below is a measured value copied from the command beside it. Where a
number in a committed file disagreed with the measurement, the file was corrected and
the correction is noted.

---

## 1. Test suites

| Suite | Command | Result |
|---|---|---|
| Core API | `dotnet test` (Fuseki env set) | **202 passed, 0 failed, 0 skipped** |
| Recommendation API | `dotnet test services/recommendation-api/Vox.RecommendationApi.slnx` | **42 passed, 0 failed, 0 skipped** |
| NLP | `pytest -q` | **60 passed** |

The Core API count rose from 182 (P4) to 202: `LinkedDataAndReasoningTests` adds
**20 tests** covering publication, withdrawal, content negotiation, the privacy
boundary and reasoning.

## 2. Gates

| Gate | Command | Result |
|---|---|---|
| SPARQL library | `tests/integration/check_queries.py` | **All 22 queries** parsed and returned documented counts |
| OpenAPI (Core) | `openapi_spec_validator contracts/openapi.yaml` | **OK** (0.5.0-P5) |
| OpenAPI (Rec.) | `openapi_spec_validator contracts/openapi-recommendation.yaml` | **OK** |
| Recommendation e2e | `tests/integration/recommendation_e2e.py` | **25/25 checks passed** |
| Linked Data | `tests/integration/validate_linked_data.py --concept p5-database` | **36/36 checks passed** |
| Dashboard | `npm run typecheck && npm run build` | clean, 267.09 kB (gzip 82.13 kB) |
| Extension | `scripts/build-extension.sh` | 13 files, 73 KB |

## 3. SHACL — complete validation of all domain entities

```
pyshacl -s semantic/shapes/vox-shapes.ttl -a <graph>
  semantic/ontology/vox.ttl          Conforms: True
  semantic/seed/demo-collection.ttl  Conforms: True
  semantic/seed/public-taxonomy.ttl  Conforms: True
```

`vox-shapes.ttl` grew from 347 to **471 triples**. P5 added shapes for the entities
that had none: `MappingStatusShape`, `KnowledgeSourceShape`, `InteractionTypeShape`,
`VisibilityShape`, `CollectionVisibilityShape`, `RuleShape` and
`InferredStatementShape`. With the nine shapes already present, every class the
ontology defines is now constrained.

**A shape that was wrong and was removed.** `SharedCollectionShape` targeted
`vox:Public` with `sh:targetNode` and required an `rdfs:label`. `vox:Public` carries a
label in the ontology and nowhere else, so **both seed graphs stopped conforming** the
moment the shape was added. It constrained a vocabulary term rather than any instance
data and was deleted rather than patched.

## 4. Reasoning — before and after

Rules live in `semantic/rules/` as SPARQL CONSTRUCT files, loaded by the same library
that loads the queries. Measured on collection `collection-292bcd854b6ea7f39b9408ebaff320c7`,
built so that each rule has work to do: hierarchy stated with `skos:narrower` only,
one one-directional `skos:related`, and one concept filed with no scheme.

### Before

| Predicate | Count |
|---|---|
| `skos:broader` | 0 |
| `skos:narrower` | 3 |
| `skos:broaderTransitive` | 0 |
| `skos:narrowerTransitive` | 0 |
| `skos:related` | 1 |
| `skos:inScheme` | 4 |

`GET /api/v1/collections/{id}/inferences` (a dry run, writes nothing):

```
r01-broader-narrower-inverse     would add 3
r02-broader-transitive           would add 0
r03-related-symmetric            would add 1
r04-scheme-membership            would add 0
pending total: 4
```

### After

`POST /api/v1/collections/{id}/inferences`:

```
triples added: 17 | rounds: 2 | 259 ms
  r01-broader-narrower-inverse     3
  r02-broader-transitive          12
  r03-related-symmetric            1
  r04-scheme-membership            1
```

| Predicate | Before | After |
|---|---|---|
| `skos:broader` | 0 | **3** |
| `skos:narrower` | 3 | 3 |
| `skos:broaderTransitive` | 0 | **6** |
| `skos:narrowerTransitive` | 0 | **6** |
| `skos:related` | 1 | **2** |
| `skos:inScheme` | 4 | **5** |

**Two rounds, not one.** The preview promises 4 because it is a single pass: r02 can
see no `skos:broader` to close over until r01 has produced it. The second round finds
the twelve transitive triples. That is why the API reports `rounds` and why the test
asserts `added >= pending` rather than equality.

### Every inferred triple, with the rule that produced it

```
ev-database    broader             ev-data         [BroaderNarrowerInverse]
ev-relational  broader             ev-database     [BroaderNarrowerInverse]
ev-indexing    broader             ev-relational   [BroaderNarrowerInverse]
ev-database    broaderTransitive   ev-data         [BroaderTransitive]
ev-relational  broaderTransitive   ev-data         [BroaderTransitive]
ev-relational  broaderTransitive   ev-database     [BroaderTransitive]
ev-indexing    broaderTransitive   ev-data         [BroaderTransitive]   <- three levels up
ev-indexing    broaderTransitive   ev-database     [BroaderTransitive]
ev-indexing    broaderTransitive   ev-relational   [BroaderTransitive]
ev-data        narrowerTransitive  ev-database     [BroaderTransitive]
ev-data        narrowerTransitive  ev-relational   [BroaderTransitive]
ev-data        narrowerTransitive  ev-indexing     [BroaderTransitive]
ev-database    narrowerTransitive  ev-relational   [BroaderTransitive]
ev-database    narrowerTransitive  ev-indexing     [BroaderTransitive]
ev-relational  narrowerTransitive  ev-indexing     [BroaderTransitive]
ev-query       related             ev-database     [RelatedSymmetric]
ev-indexing    inScheme            <the collection>[SchemeMembership]
```

Each is accompanied by a reified `rdf:Statement` carrying `vox:inferredBy` and
`prov:generatedAtTime`, which is what lets the graph view mark derived edges and what
`InferredStatementShape` validates.

**Authority.** r01 is SKOS §8.1 (`skos:broader owl:inverseOf skos:narrower`); r02 is
S22/S23; r03 is the symmetry of `skos:related`, which also skips pairs already
hierarchically related, per the S27 disjointness. **r04 is not a SKOS entailment** and
says so in its own header and in the ontology (`vox:SchemeMembership`): it is a VoX
application rule.

## 5. Inferred relationships in actual application functionality

Not a demo surface — the inferences feed two features that existed before P5.

**The recommender.** The Core API materializes entailments into the public taxonomy at
start-up, and `q15-concept-features` is the recommender's content signal.

| Feature | Before P5 | After |
|---|---|---|
| neighbour features over the public taxonomy | 15 | **118** |
| candidate pool | 20 concepts | **54 concepts** |

The rise is partly the catalogue expansion (section 6) and partly the reasoning: the
taxonomy *file* carries **59** neighbour features, the materialized graph **118** —
the entailments roughly double what the recommender has to work with.

**The knowledge-graph view** reads `q20-concept-graph`, whose `?inferred` column is
true when a reified statement attributes the edge to a rule. The view draws those
dashed and solid otherwise. Measured on the demo collection, centred on *Database*:

```
inferred  broader    -> Data systems
asserted  related    -> Query language
asserted  narrower   -> Relational database
```

A derived link that looked identical to one the user drew would be a link nobody
could audit, which is why the distinction is carried all the way to the pixel.

## 6. Public concept catalogue — expansion with documented sources

`semantic/seed/public-taxonomy.ttl`: **20 → 54 concepts**, 468 triples, SHACL
conforming, no dangling internal reference and no duplicate external identifier
(checked by script).

Every new `skos:exactMatch` was resolved from an **English Wikipedia article title**
through the Wikidata API (`action=wbgetentities&sites=enwiki`) on 2026-12-17. An
enwiki title is a unique key by construction — one article, one Wikidata item — so the
mapping needs no tie-breaking heuristic, where the label search used in P4 did.
**35 titles submitted, 34 resolved.** "Lemmatisation" did not resolve and is absent
from the file rather than present with a guessed identifier.

The expansion also added the hierarchy the P4 pool lacked: `skos:broader` 5 → 10 and
`skos:narrower` 0 → 19 in the file, closing to 29/29/40/40/60 in the store.

Romanian labels agree with Wikidata where it carries one; where it does not, the
Romanian is project-originated translation and the concept carries a comment saying so.

## 7. Linked Data validation

`tests/integration/validate_linked_data.py`, **36 checks, all passing**:

| Group | Checks |
|---|---|
| HTML | served as `text/html`; parses under **html5lib strict**; HTML5 doctype; declares a language; contains no `<script>` at all |
| RDFa | **pyRdfa 3.6.3** extracts **16 triples**; subject is the concept IRI; carries `skos:prefLabel` and the `schema:name` twin |
| Serializations | Turtle, JSON-LD and RDF/XML all served and parsed by rdflib, **17 triples each**, all describing the same subject |
| Agreement | every SKOS statement in the RDFa is backed by the Turtle |
| Schema.org | `DefinedTerm` and `DefinedTermSet` checked against schema.org's published type list, fetched live |
| Privacy | 12 forbidden predicates absent from **all four** representations; three secrets absent from the HTML |

**Two real defects the validator caught.**

*RDFa extracted nothing.* The first run reported 0 triples, which looks exactly like a
page with no RDFa in it. pyRdfa's processor graph showed the cause: without an
explicit `media_type`, it parses the page as XML, where a void element such as
`<meta charset="utf-8">` is a "mismatched tag". The validator now passes
`media_type="text/html"` and says why in a comment.

*The page emitted two predicates for one statement.* `schema:name` resolved through
RDFa 1.1's initial context to `http://schema.org/name`, while `vocab="https://schema.org/"`
made bare terms `https`. The renderer now declares `schema:` explicitly so both are
`https`; a test asserts the declaration is present.

## 8. Privacy — what publishing does not disclose

Enforced in three layers, each independently sufficient:

1. **Scope.** An anonymous read is scoped to the graphs of published collections only.
   An unpublished collection's graph is never in the dataset, so no query can reach it.
2. **Query.** `q22-public-concept-description` is a CONSTRUCT with an allow-list.
   Audited output predicates: `altLabel, definition, exactMatch, inScheme, narrower,
   prefLabel, related, title, type`. **Leaked private predicates: none.**
3. **Record shape.** `PublicResource` has no field for an owner, an interaction or a
   preference, so there is nothing for a renderer to print by accident.

Tested by `LinkedDataAndReasoningTests`, which in each case first proves the owner
*can* see the thing — otherwise a service that had lost the data would pass.

| Property | Evidence |
|---|---|
| Unpublished concepts do not resolve | `A_concept_does_not_resolve_until_its_collection_is_published` |
| Withdrawal stops resolution, keeps data | `Withdrawing_publication_makes_the_url_stop_resolving_without_destroying_data` |
| Not-found and not-published are indistinguishable | `A_concept_that_does_not_exist_is_indistinguishable_from_one_not_published` |
| One owner cannot publish another's collection | `One_owner_cannot_publish_another_owners_collection` |
| Publishing is per collection, not per account | `Publishing_one_collection_does_not_publish_another` |
| Owner is never disclosed | `Publishing_a_collection_does_not_disclose_its_owner` (4 formats) |
| Interaction history is never disclosed | `Interaction_history_is_never_part_of_a_public_representation` |

**Why reasoning is per collection graph.** A dataset-level reasoner operates over the
union default graph and could entail a triple in one user's collection from another
user's data, making inference a disclosure channel between accounts. Materialization
is therefore scoped to one named graph per call, and the API has no route that reasons
over more than one.

## 9. Content negotiation, measured

`GET /id/concept/p5-database`, anonymous, after publication:

| Request | Status | Content-Type |
|---|---|---|
| `Accept: text/html` | 200 | `text/html; charset=utf-8` |
| `Accept: text/turtle` | 200 | `text/turtle` |
| `Accept: application/ld+json` | 200 | `application/ld+json` |
| `Accept: application/rdf+xml` | 200 | `application/rdf+xml` |
| `Accept: */*` (curl's default) | 200 | `text/turtle` |
| `?format=jsonld` with `Accept: text/html` | 200 | `application/ld+json` |
| before publication, any Accept | **404** | — |

`*/*` deliberately yields data, not a page: a client expressing no preference at a
resource IRI is far more likely to be a data client, and the alternative is that every
script must opt out of a web page it cannot use.

## 10. Screenshots

| File | What it shows |
|---|---|
| `P5-screenshots/01-knowledge-graph-en.jpg` | Graph view, English. The inferred `skos:broader` edge is dashed; asserted edges solid; legend and filters present. |
| `P5-screenshots/02-knowledge-graph-ro.jpg` | The same view with the interface in Romanian and the **content** language still English — the two are separate choices. |
| `P5-screenshots/03-profile-topics-from-store.jpg` | Profile topics read from `/api/v1/topics`, with live concept counts, including the user's own collection. |
| `P5-screenshots/04-collections-ro.jpg` | Collections screen fully localized. |
| `P5-screenshots/05-public-resource-page.jpg` | The published resource page, served to an anonymous browser; content negotiation chose Romanian from `Accept-Language`. |

## 11. Defects found and fixed during P5

| # | Defect | Fix |
|---|---|---|
| 1 | `SharedCollectionShape` broke every data graph | shape removed |
| 2 | q21 selected `skos:prefLabel` for schemes, which are titled `dcterms:title` — returned 0 rows | query corrected, note added |
| 3 | q20 documented 6 rows, measured 3; q22 documented 13, measured 20 | headers corrected to measured values |
| 4 | Inference preview over-counted (6 vs 3): r01/r02 emitted both directions even when one existed | each UNION branch now binds distinct variables |
| 5 | `INode.CopyNode` does not exist in dotNetRDF 3 | assert the triple directly |
| 6 | RDFa extracted 0 triples | pass `media_type="text/html"` to pyRdfa |
| 7 | Page emitted `http` and `https` schema.org predicates | `schema:` declared explicitly |
| 8 | q20 failed at Fuseki with "Unresolved prefixed name: rdf:subject" — the query library strips each file's own PREFIX lines and the configured block lacked `rdf:` | `rdf:` added to `VoxVocabulary.SparqlPrefixes`; the stripping is now documented as the reason |
| 9 | **r04 invented a scheme membership.** Its filter excluded only the scheme being added, so in a graph holding several schemes it gave a concept a second one. Run over the public taxonomy it put SPARQL into "Data systems" because that is where "Query language" lives. SKOS permits it, so nothing complained; it simply made a topic mean something its curator had not said. | filter now requires the concept to have **no** scheme at all; graph reloaded and re-materialized; `inScheme` back to 54 |
| 10 | `build-extension.sh` did not copy `_locales/`, so the localized manifest's `__MSG_` placeholders would not resolve and Chrome would refuse the load | files copied and added to the script's own completeness check |

Defect 9 is the one worth reading. It was found by the recommendation e2e gate
reporting a pool of 55 where 54 was expected — a one-triple discrepancy that turned
out to be a rule applied outside the precondition stated in its own header.
