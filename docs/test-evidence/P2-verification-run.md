# P2 verification run

Recorded on 2026-12-17 against the containerised stack. Every number below was
produced by the commands shown; none is estimated.

```
$ docker compose ps
vox-core-api   Up (healthy)
vox-fuseki     Up (healthy)
vox-nlp        Up (healthy)

$ curl -s http://127.0.0.1:8081/health
{"status":"healthy","tripleStore":{"reachable":true,"tripleCount":995},
 "nlp":{"reachable":true,"languages":["en", "ro"]},
 "sparqlQueries":[... 11 queries ...]}
```

## 1. Extraction on real web pages

Requirement 6 asks for real pages, not fixtures. These five were fetched live from
the public web with a generic, contact-free User-Agent
(`VoX-WADe-StudentProject/0.2`), saved, and pushed through the running API.

| Page | Lang | HTML | Text kept | Removed | Blocks | Candidates | After dedup | Parse | NLP | End-to-end (median of 3) |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Knowledge graph | en | 265,734 | 19,845 (7.47%) | 210 | 91 | 839 | 656 | 5 ms | 3670 ms | 3742 ms |
| SPARQL | en | 226,941 | 16,872 (7.43%) | 144 | 99 | 455 | 335 | 9 ms | 2079 ms | 2070 ms |
| Overview | en | 229,600 | 12,783 (5.57%) | 11 | 78 | 363 | 284 | 3 ms | 1190 ms | 1244 ms |
| Bază de date | ro | 122,341 | 5,531 (4.52%) | 63 | 65 | 172 | 143 | 2 ms | 243 ms | 253 ms |
| Limbaj de programare | ro | 181,182 | 4,236 (2.34%) | 90 | 69 | 154 | 128 | 4 ms | 181 ms | 193 ms |

Between 92% and 98% of each page's HTML is discarded as markup, navigation,
scripts, forms and advertisements.

The English pages are slower because they are longer *after* parsing, not before:
the MDN page is a larger file than the Romanian database article but yields less
text, and finishes in a fifth of the time of the Knowledge graph article. Cost
tracks extracted text, which is the thing the models actually read.

These are measurements on one developer machine (Windows 10, Docker Desktop), three
consecutive runs each, single concurrency, no warm-up control and no repetition
across machines. They are not a benchmark and should not be quoted as one.

### Knowledge graph — English

`https://en.wikipedia.org/wiki/Knowledge_graph`

Detected **en**, confident: True — 3 Romanian signal(s) vs 232 English over 712 words

| Score | Term | Freq | Words | Lemma | Why it scored |
|---:|---|---:|---:|---|---|
| 1.00 | knowledge graphs | 48 | 2 | knowledge graph | appears 48×; used in the title or a heading |
| 0.65 | Entity alignment | 7 | 2 | — | a 2-word phrase; appears 7× |
| 0.57 | reasoning | 7 | 1 | — | appears 7×; introduced early in the page |
| 0.56 | Semantic Web | 6 | 2 | — | a 2-word phrase; appears 6× |
| 0.55 | data | 7 | 1 | datum | appears 7×; introduced early in the page |
| 0.54 | edges | 5 | 1 | edge | used in the title or a heading; introduced early in the page |
| 0.50 | relationships | 10 | 1 | relationship | appears 10×; introduced early in the page |
| 0.49 | knowledge base | 3 | 2 | — | a 2-word phrase; introduced early in the page |
| 0.49 | graph neural networks | 4 | 3 | graph neural network | a 3-word phrase; introduced early in the page |
| 0.49 | definition | 5 | 1 | — | appears 5×; introduced early in the page |

A stored context for **knowledge graphs** (Paragraph, 166 chars):

> In knowledge representation and reasoning, a knowledge graph is a knowledge base that uses a graph-structured data model or topology to represent and operate on data.

### SPARQL — English

`https://en.wikipedia.org/wiki/SPARQL`

Detected **en**, confident: True — 4 Romanian signal(s) vs 292 English over 837 words

| Score | Term | Freq | Words | Lemma | Why it scored |
|---:|---|---:|---:|---|---|
| 0.62 | SPARQL endpoint | 5 | 2 | — | appears 5×; a 2-word phrase |
| 0.60 | SPARQL queries | 5 | 2 | sparql query | appears 5×; a 2-word phrase |
| 0.59 | language | 10 | 1 | — | appears 10×; introduced early in the page |
| 0.59 | implementations | 5 | 1 | implementation | appears 5×; introduced early in the page |
| 0.57 | subject | 10 | 1 | — | appears 10×; introduced early in the page |
| 0.57 | triples | 10 | 1 | triple | appears 10×; introduced early in the page |
| 0.55 | Query forms | 2 | 2 | query form | a 2-word phrase; appears 2× |
| 0.55 | Semantic Web | 3 | 2 | — | a 2-word phrase; appears 3× |
| 0.55 | person | 12 | 1 | — | appears 12×; introduced early in the page |
| 0.54 | data | 8 | 1 | datum | appears 8×; introduced early in the page |

A stored context for **SPARQL endpoint** (Paragraph, 136 chars):

> There exist tools that allow one to connect and semi-automatically construct a SPARQL query for a SPARQL endpoint, for example ViziQuer.

### Overview of HTTP — English

`https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Overview`

Detected **en**, confident: True — 11 Romanian signal(s) vs 331 English over 816 words

| Score | Term | Freq | Words | Lemma | Why it scored |
|---:|---|---:|---:|---|---|
| 0.72 | server | 29 | 1 | — | appears 29×; introduced early in the page |
| 0.72 | HTTP messages | 9 | 2 | http message | appears 9×; a 2-word phrase |
| 0.68 | messages | 20 | 1 | message | appears 20×; introduced early in the page |
| 0.67 | client | 17 | 1 | — | appears 17×; introduced early in the page |
| 0.66 | user-agent | 5 | 2 | user agent | a 2-word phrase; appears 5× |
| 0.64 | connection | 19 | 1 | — | appears 19×; introduced early in the page |
| 0.63 | response | 10 | 1 | — | appears 10×; introduced early in the page |
| 0.62 | requests | 29 | 1 | request | appears 29×; introduced early in the page |
| 0.57 | HTTP request | 6 | 2 | — | a 2-word phrase; appears 6× |
| 0.57 | Web browser | 5 | 2 | — | a 2-word phrase; appears 5× |

A stored context for **server** (Paragraph, 105 chars):

> Each individual request is sent to a server, which handles it and provides an answer called the response.

### Bază de date — Romanian

`https://ro.wikipedia.org/wiki/Baz%C4%83_de_date`

Detected **ro**, confident: True — 332 Romanian signal(s) vs 17 English over 783 words; 183 Romanian diacritic(s)

| Score | Term | Freq | Words | Lemma | Why it scored |
|---:|---|---:|---:|---|---|
| 0.77 | Baze de date | 29 | 3 | bază de dată | appears 29×; a 3-word phrase |
| 0.72 | date | 55 | 1 | dată | appears 55×; introduced early in the page |
| 0.47 | baze | 2 | 1 | bazelor | used in the title or a heading; introduced early in the page |
| 0.44 | informațiile | 6 | 1 | informație | introduced early in the page; appears 6× |
| 0.41 | instrucțiune SQL | 1 | 2 | — | a 2-word phrase; introduced early in the page |
| 0.41 | disponibilitatea aplicației | 1 | 2 | disponibilitate aplicație | a 2-word phrase; introduced early in the page |
| 0.41 | întreg globul | 1 | 2 | — | a 2-word phrase; introduced early in the page |
| 0.41 | posibilitatea extinderii | 1 | 2 | posibilitate extinderii | a 2-word phrase; introduced early in the page |
| 0.41 | vedere sarcina | 1 | 2 | vedere sarcină | a 2-word phrase; introduced early in the page |
| 0.40 | flexibil mod | 1 | 2 | — | a 2-word phrase; introduced early in the page |

A stored context for **Baze de date** (Paragraph, 239 chars):

> O bază de date, uneori numită și bancă de date (abreviat BD), reprezintă o modalitate de stocare a unor informații și date pe un suport extern (un dispozitiv de stocare), cu posibilitatea extinderii ușoare și a regăsirii rapide a …

### Limbaj de programare — Romanian

`https://ro.wikipedia.org/wiki/Limbaj_de_programare`

Detected **ro**, confident: True — 204 Romanian signal(s) vs 32 English over 615 words; 121 Romanian diacritic(s)

| Score | Term | Freq | Words | Lemma | Why it scored |
|---:|---|---:|---:|---|---|
| 0.83 | programare | 7 | 1 | — | appears 7×; used in the title or a heading |
| 0.74 | limbaj de programare | 4 | 3 | — | appears 4×; a 3-word phrase |
| 0.64 | program | 4 | 1 | — | appears 4×; used in the title or a heading |
| 0.60 | limbaj mașină | 4 | 2 | — | appears 4×; a 2-word phrase |
| 0.60 | limbaje de generația | 5 | 3 | limbaj de generație | appears 5×; a 3-word phrase |
| 0.52 | LISP | 5 | 1 | — | appears 5×; introduced early in the page |
| 0.51 | Wayback Machine | 2 | 2 | — | a 2-word phrase; appears 2× |
| 0.48 | Java | 4 | 1 | — | appears 4×; introduced early in the page |
| 0.47 | Fortran | 4 | 1 | — | appears 4×; introduced early in the page |
| 0.46 | Borland Delphi | 2 | 2 | — | a 2-word phrase; appears 2× |

A stored context for **programare** (Paragraph, 139 chars):

> Un limbaj de programare este un limbaj formal de expresii și reguli (sau tehnici) valide de formulare a instrucțiunilor pentru un computer.

## 2. Named-graph isolation between users

Requirement 7. The store is configured with `tdb2:unionDefaultGraph`, so an
unscoped query sees every user's data merged together. Isolation therefore cannot
rest on queries being written carefully — it rests on the dataset the endpoint is
told to assemble.

### The hazard, demonstrated directly

The same COUNT query, asked three ways against the live store:

```
# No scoping — the union default graph. This is what the application must never do.
$ curl --get "http://127.0.0.1:3030/vox/query" \
    --data-urlencode "query=SELECT (COUNT(*) AS ?n) WHERE { ?s ?p ?o }"
995

# Scoped to one collection's named graph
$ curl --get "http://127.0.0.1:3030/vox/query" \
    --data-urlencode "default-graph-uri=https://example.org/vox/graph/collection/<id>" \
    --data-urlencode "query=SELECT (COUNT(*) AS ?n) WHERE { ?s ?p ?o }"
174

# Scoped to a graph that does not exist
0
```

The dataset the query runs against *is* the set of graphs the caller may read. Nothing
is filtered after the fact, so a forgotten `FILTER` cannot leak another user's data.

### Through the API

Two users, each owning a collection the other cannot see:

```
# No identity at all
GET /api/v1/collections                      -> HTTP 401

# Each user lists only their own
alice -> ['collection-ff84a02024b…', 'collection-2d2f5559ea8…']
bob   -> ['collection-ca14a408871…', 'collection-96115c50bb0…']

# Bob asks for Alice's collection by its exact identifier
bob   -> alice's terms                       -> HTTP 404
bob   -> alice's export                      -> HTTP 404
bob   -> alice's provenance                  -> HTTP 404
bob   -> writes into alice's collection      -> HTTP 404

# Alice reads her own
alice -> her own terms                      -> HTTP 200

# An email address is refused rather than hashed and stored
X-Vox-User: someone@example.com             -> HTTP 401
```

`404` for "not yours" is the same answer as for "does not exist". The two are
deliberately indistinguishable: telling them apart would let a caller enumerate
which collection identifiers exist.

## 3. Romanian handling

Requirement 3 asks for proper Romanian support. Three problems arise in Romanian
that do not arise in English, and each was found by running real pages rather than
by reasoning about the language.

### Enclitic definite articles

Romanian marks the definite article as a suffix, so `graf`, `graful` and
`grafurile` are the same word. spaCy often leaves the article attached, which
split one term into three on the first real run.

Folding is applied to the matching key only. The label shown and stored is always
the surface form the page used, so a wrong guess costs a merge that did not happen
rather than a word displayed incorrectly.

```
graf      -> graf        graful       -> graf       same key
grafuri   -> graf        grafurile    -> graf       same key
grafuri   -> graf        grafurilor   -> graf       same key
baze      -> baze        bazele       -> baze       same key
baze      -> baze        bazelor      -> baze       same key
limbaj    -> limbaj      limbajul     -> limbaj     same key
limbaj    -> limbaj      limbajului   -> limbaj     same key
limbaje   -> limbaje     limbajele    -> limbaje    same key
date      -> date        datele       -> date       same key

short words protected from the same rule:
   sul -> sul, ale -> ale, cele -> cele, mele -> mele, ele -> ele, le -> le
```

An earlier version of this table listed `ele` and `elor`, which removed the plural
marker along with the article: `bazele` became `baz` while plain `baze` stayed
`baze`, so the two never merged. The article there is `le` and `lor`.
`test_articulated_and_bare_forms_fold_to_one_key` pins all nine pairs.

### Capitalisation defeating the lemmatizer

On the Romanian database article, the heading `Baze de date` and the running-text
`baze de date` stayed separate. Printing the model's own output showed why:

```
  Baze       pos=NOUN   lemma=Baze
  de         pos=ADP    lemma=de
  date       pos=NOUN   lemma=dată
  si         pos=PRON   lemma=si
  baze       pos=NOUN   lemma=bază
  de         pos=ADP    lemma=de
  date       pos=NOUN   lemma=dată
  distribuite pos=ADJ    lemma=distribuit
```

Both are tagged `NOUN`; capitalisation alone makes the lemmatizer return `Baze`
unchanged while lower-case `baze` correctly yields `bază`. Romanian plurals are
irregular, so no suffix rule repairs this.

The document supplies the repair instead. Each lower-case form is mapped to the
lemma the model gave it *in that document*, and a capitalised token whose own
lemmatization was a no-op borrows it. Nothing is guessed: a form is rewritten only
where the page itself provides the evidence.

### Diacritics

Both the comma-below letters and the legacy cedilla forms occur on real pages,
often within one document. They are normalised to the comma-below forms, and text
that has lost its diacritics entirely is still detected as Romanian by morphology:

```
# cedilla vs comma-below normalisation
  cunoştinţe     U+0069 -> cunoștințe
  cunoștințe     U+0069 -> cunoștințe
  mașină         U+0103 -> mașină
  maşină         U+0103 -> mașină

# matching keys: inflected forms collapse, display is preserved
  Graful de cunoștințe       -> graf de cunostinte
  graf de cunoștințe         -> graf de cunostinte
  Grafurile de cunoștințe    -> graf de cunostinte
  GRAFURI DE CUNOSTINTE      -> graf de cunostinte

# language detection on real-page text
  ro  score=0.87  confident=True   Romanian with the diacritics stripped — the usual failure of naive detectors
      7 Romanian signal(s) vs 1 English over 27 words
  ro  score=1.00  confident=True   Romanian with diacritics
      4 Romanian signal(s) vs 0 English over 12 words; 2 Romanian diacritic(s)
  en  score=1.00  confident=True   English
      0 Romanian signal(s) vs 5 English over 14 words
  en  score=0.00  confident=False  a three-word heading: scores high but is not confident
      no language markers found; fell back to the declared language

# a mislabelled page: the declaration is a hint, not the truth
  declared "en", detected ro (confident=True) -> analysed as ro
      11 Romanian signal(s) vs 1 English over 32 words; 3 Romanian diacritic(s)
```

## 4. What the parser discards

Requirement 2. Most of these are negative assertions — the test asserts that something
is *absent* from the extracted text, because a parser that is good at keeping content
is not the same as one that reliably drops the rest.

```
$ dotnet test --filter FullyQualifiedName~HtmlParsingTests
```

| Test | What it proves |
|---|---|
| `Script_and_style_content_never_survives` | Inline JavaScript and CSS are not text |
| `Navigation_and_chrome_are_removed` | `nav`, `header`, `footer`, `aside` |
| `Advertisements_are_removed` | Class, id and role markers |
| `Cookie_banners_are_removed` | Consent and GDPR notices |
| `Form_controls_are_removed` | A search box must not become vocabulary |
| `Hidden_elements_are_removed` | `[hidden]`, `aria-hidden`, `display:none` |
| `Citation_markers_are_removed_from_the_text` | `limbajul D[4` was a real extracted term |
| `Only_short_numeric_brackets_are_stripped` | `[see below]` survives; `[12]` does not |
| `A_page_whose_content_lives_in_a_boilerplate_named_container_is_kept` | The >50% rule |
| `Romanian_diacritics_survive_parsing` | No mangling before the NLP service |
| `Non_breaking_and_zero_width_characters_are_normalised` | NBSP, U+200B, soft hyphen |
| `Nested_blocks_are_not_counted_twice` | Frequency would otherwise be inflated |
| `Parsing_makes_no_network_request` | No requester registered: no SSRF through a capture |

The last one matters most. AngleSharp is configured with no requester at all, so a
captured page carrying `<img src="http://internal-host/...">` is parsed as text and
nothing is fetched.

## 5. The save path, end to end

Requirement 4 and 5: the extension's review interface, and what reaches the store.
Three terms were ticked in the popup and saved. The popup reported:

> **Saved 3 terms** — 100 triples written, with provenance back to this page.

Read back out of the store through the ordinary SPARQL-backed endpoint:

```
$ curl "/api/v1/collections/{id}/terms?lang=ro" -H "X-Vox-User: alice-p2"
  limbaj de programare       mentions=6
  limbaj mașină              mentions=6
  programare                 mentions=6
  limbaje de generația       mentions=3
  program                    mentions=3
```

And the provenance chain, queried directly against the collection's named graph:

```
  label,score,context
  programare,0.8303,Specificarea constă practic în întocmirea/scrierea program
  programare,0.8303,Un limbaj de programare are definite un set de reguli sint
  programare,0.8303,Un limbaj de programare este un limbaj formal de expresii 
  limbaj de programare,0.7375,Limbaj de programare. „High Level Language”.
  limbaj de programare,0.7375,Un limbaj de programare are definite un set de reguli sint
  limbaj de programare,0.7375,Un limbaj de programare este un limbaj formal de expresii 
```

Every saved term carries its score, the sentence it came from, and a link back to
the page — stored as RDF, queried as RDF, with the diacritics intact.

### Saving is idempotent

The first version of this section showed every context twice. That was a real
defect, found here rather than by reasoning: concept IRIs are derived from the
term so concepts stayed single, but occurrence IRIs were minted fresh on each
save, so extracting one page from a script and again from the extension doubled
every mention count.

Occurrence IRIs are now derived from concept, page and context, and a save first
removes what that page previously contributed to that graph. Re-extracting a page
corrects the collection instead of growing it:

```
save 1: 5 concepts, 163 triples
save 2: 5 concepts, 163 triples
```

```
  label,occurrences
  limbaj de programare,3
  limbaj mașină,3
  limbaje de generația,3
  program,3
  programare,3
```

`SaveIdempotencyTests` pins both halves: the count does not grow, and a re-save
with a changed score replaces the stored value rather than adding a second one —
which matters because `vox:extractionScore` is `sh:maxCount 1`, so an accumulated
value would make every later write of that collection fail validation.

## 6. Automated test results

```
$ cd services/core-api && dotnet test
Passed!  -  Failed: 0, Passed: 96, Skipped: 0, Total: 96, Duration: 24 s

$ cd services/nlp && python -m pytest -q
49 passed in 2.22s
```

**145 tests, all passing.** The skip in the P1 run was the DBpedia lookup, which was
reachable this time; it is a `SkippableFact` so a network outage reports a skip rather
than a red build.

| Suite | Tests | What it covers |
|---|---:|---|
| `HtmlParsingTests` | 23 | Content extraction and, mostly, what must *not* survive |
| `ShaclValidationTests` | 12 | The shapes, including the ones that refuse personal data |
| `GraphIsolationTests` | 12 | Per-user named-graph isolation, scope algebra, identifier rules |
| `SparqlInjectionTests` | 11 | Parameterised queries against injection, with a real scope |
| `ScoringTests` | 9 | Score bounds, weights summing to 1, explanation matches score |
| `RdfStoreIntegrationTests` | 8 | The write path and query library, now all graph-scoped |
| `ExternalSourceSpikeTests` | 6 | Wikidata and DBpedia lookups (skippable when offline) |
| `QueryShapeTests` | 4 | Every query in `semantic/queries/` parses and is scoped |
| `DescribeScopingTests` | 3 | The `default-graph-uri` / `GRAPH` clause trap, WebPage shape |
| `SaveIdempotencyTests` | 2 | Re-extracting a page corrects rather than duplicates |
| `RequestValidationTests` | 6 | Required and length constraints on the request contracts |
| **Core API total** | **96** | |
| `test_language.py` | 32 | Detection, diacritics, article folding, short-text confidence |
| `test_extraction.py` | 17 | Multi-word terms, lemmatization, dedup, contexts |
| **NLP total** | **49** | |

## 7. Known limitations

Recorded because they are real and observable, not because they are acceptable.

**Extraction quality**

- Romanian produces low-scoring noise phrases from adjacent noun runs — `vedere
  sarcina`, `flexibil mod`, `întreg globul`. They rank below real terms, but they are
  present. The token-run pass is the only phrase pass available for Romanian, so
  tightening it costs genuine genitive constructions.
- Parenthetical examples become terms: `ex. Java`, `ex. Brainfuck` from `(ex. Java)`.
- `knowledge graph stores entities` became the 4-word term `knowledge graph store
  entity`, because spaCy tagged `stores` as a noun.
- Component words still appear beside their phrase: `Baze de date` 0.77 alongside
  `date` 0.72 and `baze` 0.47. The substring fold keeps a component only when it is
  substantially more frequent than the phrase, which is right for `date` (a word in
  its own right) and wrong for `baze`.
- No Romanian noun-chunk iterator exists in spaCy, so Romanian phrase detection is
  structurally weaker than English.

**Scope and deployment**

- `X-Vox-User` is identification with no proof. It is not authentication and must not
  be deployed publicly as it stands.
- Captures over 2,000,000 characters are refused. A 2,117,814-character Romanian
  Wikipedia page returned `400` with the actual size and a suggestion to select part
  of the page — correct behaviour, but a real ceiling.
- The extension cannot be installed by automation (`chrome://extensions` is closed to
  it), so the screenshots come from `apps/extension/dev/preview.html`, which renders
  the real `popup.html`, `popup.css` and `popup.js` against the running API with the
  Chrome APIs stubbed. The packed extension has not been loaded into a browser in
  this run, and that is the one P2 claim without direct evidence.
- Timings are from one machine, three runs, single concurrency. Not a benchmark.

## 8. Request validation

Found while checking the OpenAPI document against the running API: a body missing
a required field bound as `null`, flowed through to the RDF writer, and surfaced as
a 500 with no usable message. The DataAnnotations on the contracts were
documentation only — nothing enforced them.

`AddValidation()` makes them real. Before and after, same requests:

```
POST /api/v1/collections  {}                         -> HTTP 400   (was 500 or 201)
POST /api/v1/collections  {"titleEn":""}             -> HTTP 400   (was 500 or 201)
POST /api/v1/collections  {"titleEn":null}           -> HTTP 400   (was 500 or 201)
POST /api/v1/collections  {"titleEn":"Valid title"}  -> HTTP 201   (was 201)
POST .../concepts         {}                         -> HTTP 400   (was 500)
```

The 400 now names the field that was wrong:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "TitleEn": [
      "The TitleEn field is required."
    ]
  }
}
```

An empty title previously returned `201` and created a collection with no title,
which is worse than the 500: it stored bad data rather than refusing it.

### The contract matched the code only after it was checked

The same probe found a second defect. `POST /api/v1/collections/{collectionId}/terms`
had been written into the OpenAPI document under a second copy of a path key that
already carried the `get` operation. YAML keeps the last of a duplicate key, so the
save endpoint disappeared from the contract — and the document still validated,
because a spec that omits an endpoint is not an invalid spec.

```
$ python - <<'PY'   # before
print(list(spec['paths']['/api/v1/collections/{collectionId}/terms']))
['get']

$ python - <<'PY'   # after
['get', 'post']
```

CI now fails on a duplicate key anywhere in the document, and separately probes every
documented path against the running stack and fails if one is not routed. Both gates
were checked against a planted fault, not just against passing input.

`RequestValidationTests` pins the constraints at the contract level. There is no
in-process HTTP harness in this project yet, so the pipeline behaviour above is
evidenced by recorded command output rather than by a test — a gap worth closing
in P3, where endpoint-level tests start to earn their keep.
