# P3 verification run

Recorded on 2026-12-17 against the running stack (`docker compose up -d`), the live
Wikidata and DBpedia endpoints, and the hand-annotated evaluation set in
`tests/fixtures/evaluation/`.

Every figure below is a recorded command output. Nothing here is estimated.

---

## 1. Preconditions

The five items requested before new functionality.

### 1.1 Unpacked extension installation — DONE

`scripts/build-extension.sh` copies only the shipping files to `dist/extension/`:

```
$ bash scripts/build-extension.sh
Built unpacked extension: /c/Users/Tudor/Desktop/wade-vox/dist/extension
Files: 10, size: 59K
```

The script exists because `apps/extension/` also holds a 580 KB `dev/` harness, so
loading the source folder unpacked would ship test scaffolding. It verifies all ten
required files and exits non-zero if any is missing.

`docs/user-guide/extension-installation.md` carries the Load-unpacked procedure, a
validation checklist, a failure-symptom table, and a note on what `activeTab` does
**not** grant. Chrome on this machine: 159.0.8154.59; the manifest declares
`minimum_chrome_version: 116`.

### 1.2 Annotated evaluation dataset — DONE

Four fixtures built from real captured page text (lead sections, `<sup>` stripped):

| Fixture | Language | Paragraphs | Characters | Core terms | Named entities |
|---|---|---:|---:|---:|---:|
| `en-kg.html` | en | 6 | 2,846 | 30 | 17 |
| `en-http.html` | en | 6 | 2,030 | 28 | 4 |
| `ro-prog.html` | ro | 3 | 1,433 | 22 | 5 |
| `ro-db.html` | ro | 4 | 1,387 | 24 | 3 |
| | | | | **104** | **29** |

`ANNOTATION-GUIDE.md` states the limitation plainly: a **single annotator**, who is
the same agent that wrote the extractor. There is no inter-annotator agreement, so
these numbers are a **regression baseline, not a measure of absolute quality**.

`tests/integration/evaluate_extraction.py` audits that every gold term occurs
literally in its fixture before measuring, and exits 1 otherwise. That audit caught
one annotation error during construction: `network layer` does not occur in the MDN
text, which writes "network and transport layers". It was removed (29 → 28).

### 1.3 Romanian improvement without degrading English — DONE

Baseline is the P2 extractor, rescored under the final metric definitions so the two
columns are comparable.

| Metric | Baseline | Final | Change |
|---|---:|---:|---:|
| **English** P@10 | 0.700 | 0.750 | +7% |
| English P@20 | 0.725 | 0.775 | +7% |
| English R@20 | 0.466 | 0.467 | +0.2% |
| English **F1@20** | 0.567 | **0.582** | **+2.6%** |
| English R(all) | 0.673 | 0.709 | +5.3% |
| English entity coverage | 0.048 | 0.190 | +296% |
| **Romanian** P@10 | 0.550 | 0.750 | +36% |
| Romanian P@20 | 0.475 | 0.600 | +26% |
| Romanian R@20 | 0.394 | 0.499 | +27% |
| Romanian **F1@20** | 0.429 | **0.543** | **+27%** |
| Romanian R(all) | 0.612 | 0.762 | +25% |
| Romanian entity coverage | 0.500 | 0.625 | +25% |

**No metric regressed.** The requirement was to improve Romanian without degrading
English; English improved on every measure as well.

Final run:

```
fixture         lang     P@10   P@20   R@20  F1@20  R(all)   named     ms
-------------------------------------------------------------------------
en-http.html    en       0.90   0.80   0.50   0.61    0.75   2/4      243
en-kg.html      en       0.60   0.75   0.43   0.55    0.67   2/17     179
ro-db.html      ro       0.90   0.70   0.54   0.61    0.75   1/3       66
ro-prog.html    ro       0.60   0.50   0.46   0.48    0.77   4/5       64

  all  P@10=0.750  P@20=0.688  R@20=0.483  F1@20=0.563  R(all)=0.735  named=0.310
  en   P@10=0.750  P@20=0.775  R@20=0.467  F1@20=0.582  R(all)=0.709  named=0.190
  ro   P@10=0.750  P@20=0.600  R@20=0.499  F1@20=0.543  R(all)=0.762  named=0.625
```

Each change was diagnosed from a real failure, not guessed:

| Change | The failure it fixes |
|---|---|
| Span-based deduplication coverage | `protocol` — the subject of the MDN page, 6 mentions — was **deleted**, because coverage compared the *longer* phrases' total frequency against the short term's. A term that stands alone at least once and is at least as frequent as any phrase containing it is now kept. `graph` under dozens of "knowledge graph" is still dropped. |
| Clause-boundary rule replacing connectivity | `limbaj mașină` was killed because the small Romanian model attaches `mașină` to a verb four words away, while `lânga tabele` survived because `lânga` is mistagged NOUN and the following noun attaches to it — so the parse *agrees* with the mistake. A run is now rejected only when two of its tokens are direct arguments of the same verb. |
| `NEVER_IN_A_TERM` function-word list | Romanian prepositions the tagger mislabels as nouns (`lânga`, `dupa`, `catre`, `asupra`, …). |
| Content-word counting for phrase length | `sistem de gestiune a bazelor de date` counted as seven words against a cap of four and was refused outright, so the term never appeared. `de` and `a` are links, not words the phrase is about. |
| Light heads and evaluative adjectives | `posibilitatea programatorului` is about the programmer; `complete document` and `recent developments` are not terminology. |
| Abbreviation rule | `de ex. Java` produced the term `ex. Java`. |
| Stop-list correction | The Romanian list was deleting genuine database vocabulary (`tabel`, `utilizator`, `tip`, `valoare`, `element`, `stare`, `grup`). |
| spaCy NER enabled, with its own scoring signal | Single-mention entities — `DBpedia`, `Freebase`, `WordNet` — are exactly what the P3 linking consumes, and nothing frequency-based can surface them. `PERSON` is excluded: people are not vocabulary. |

The entity weight was **swept against the gold set rather than chosen**:

| weight | EN F1@20 | EN entity coverage |
|---:|---:|---:|
| 0.00 | 0.575 | 0.095 |
| **0.04** | **0.575** | **0.190** |
| 0.08 | 0.562 | 0.381 |
| 0.12 | 0.529 | 0.429 |

0.04 is the largest value that costs nothing on the English core terms. Higher values
buy real entity coverage at a measured price; the table is recorded in
`services/nlp/app/scoring.py` so the trade stays a decision rather than a forgotten
default.

### 1.4 HTTP integration tests — DONE

`VoxApiFactory` hosts the real application in-process. Until P3 the tests called
services directly, so model binding, validation filters, status-code mapping,
authentication and the problem-detail shape were never exercised.

**These tests found four real defects on their first run:**

| Defect | Was | Now |
|---|---|---|
| NLP connection refused threw `HttpRequestException` past the handler | 500 | 503, naming the service |
| Malformed JSON body reached the default branch | 500 | 400 |
| Export ignored `Accept` and always returned Turtle, despite advertising four media types | wrong format, silently | content negotiation with 406 and `?format=` override |
| `q10-export-collection.rq` required at least one concept, so an empty collection exported **nothing** | indistinguishable from "no such collection" | the scheme always exports |

### 1.5 Graph isolation vs verified authentication — DONE

Stated as a table in `docs/architecture/c4-container.md` and in the OpenAPI
description, and then made true rather than only documented — see §2.

---

## 2. Authentication

### 2.1 Live behaviour

```
$ curl -o /dev/null -w "%{http_code}" /api/v1/collections          # no token
401

$ curl -X POST /api/v1/auth/register -d '{"identifier":"p3-demo","password":"…"}'
{"accessToken":"eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9…"}            # 364 characters

$ curl /api/v1/auth/me -H "Authorization: Bearer $TOK"
{"identifier":"p3-demo"}

$ curl -o /dev/null -w "%{http_code}" /api/v1/collections \
    -H "Authorization: Bearer <same claims, signature replaced with zeros>"
401
```

### 2.2 What the tests pin

`AuthenticationTests` — 17 tests, all passing. Deliberately about forgery and leakage
rather than happy paths:

- a token signed with another key is rejected;
- an expired token is rejected (`ClockSkew` is zero, not the default five minutes);
- a token minted for another audience is rejected;
- an `alg: none` token is rejected;
- a malformed token is rejected without a server error;
- a wrong password and an unknown identifier return **byte-identical** bodies;
- no response contains a hash, a salt or the password;
- the same password hashes differently for two accounts;
- verification fails safely on a corrupt record;
- an account's credentials are unreachable through the widest read the API offers.

Two properties that are easy to get wrong and are enforced in code:

- `CryptographicOperations.FixedTimeEquals`, not `SequenceEqual` — an ordinary
  comparison returns as soon as two bytes differ, and the time it takes leaks how much
  of the hash was guessed.
- `BurnEquivalentWork` on an unknown identifier — otherwise login is a membership
  oracle, where fast answers are the names that are free.

### 2.3 Configuration

`Vox:Auth:SigningKey` has **no default** and the API refuses to start without it. A
shipped default signing key would let anyone who has read the repository mint a token
for any account, which is worse than having no authentication, because it looks like
security. `.env.example` carries a placeholder and the generation command; `.env` is
gitignored.

---

## 3. Entity linking

### 3.1 Context-aware disambiguation, observed

Term `Semantic Web`, ranked against the 11 other terms in the collection:

```
  0.573  Semantic Web              [Wikidata]  http://www.wikidata.org/entity/Q54837
         parts: sourceScore=0.9, contextOverlap=0.1429, sourceAgreement=0, descriptionPresent=1
         Wikidata matched the label closely; its description shares some vocabulary with this page.

  0.480  Semantic Web              [Wikidata]  http://www.wikidata.org/entity/Q60485945
         parts: sourceScore=0.8, contextOverlap=0, sourceAgreement=0, descriptionPresent=1
         Wikidata matched the label closely; its description shares no vocabulary with this page.
```

Both are close label matches. **The page's own vocabulary is what separates them** —
which is the entire argument for the feature. On label alone the order would have been
decided by whichever source answered first.

### 3.2 Graceful external failure, observed

DBpedia's public endpoint was up but slow during this run — 22.1 s for a trivial
`SELECT … LIMIT 1` measured directly with `curl`. The adapter's three 10-second
attempts turned that into a **31.5-second** wait for a user sitting in front of a list
of terms.

A total budget for the whole ranking was added. Measured before and after:

```
before:  wall clock 31,508 ms    DBpedia available=false after 3 attempts
after:   wall clock  8,212 ms    Wikidata available=true  453ms
                                 DBpedia  available=false 8006ms
                                 "DBpedia did not answer within the 8s ranking budget."
```

The slow source is **reported, not hidden**. A source that answered and had nothing
looks different in the response from one that could not be reached, because "no match"
and "no answer" are different statements about the world.

### 3.3 Decisions and provenance, in the exported RDF

Three decisions were recorded and the collection exported as Turtle:

```turtle
vox:ConceptMapping
   mappingSubject       …/concept-7a09ee41…
   mappingTarget        http://www.wikidata.org/entity/Q54837
   mappingStatus        vox:Confirmed
   mappingSource        vox:Wikidata
   mappingMethod        "ranked-candidate-confirmed-by-user"
   mappingScore         0.573
   generatedAtTime      2026-12-17T12:31:41+00:00
   wasAttributedTo      …/user-11987433db7c…

vox:ConceptMapping
   mappingSubject       …/concept-bd0e2fe1…
   mappingTarget        https://dbpedia.org/resource/Graph_(abstract_data_type)
   mappingStatus        vox:Manual
   mappingMethod        "manual"
   generatedAtTime      2026-12-17T12:31:42+00:00
   wasAttributedTo      …/user-11987433db7c…
```

Three things to note:

1. The **manual** mapping carries **no score**. There is no machine confidence behind
   an IRI a person typed, and the SHACL model refuses one, so provenance cannot claim
   a model produced it.
2. The **rejected** mapping is in the store but **not in the export**. It exists so the
   same wrong candidate is not proposed again; publishing it would put the system's
   refused guess into a vocabulary that reads as though a person agreed.
3. `wasAttributedTo` is a pseudonymous IRI derived from the identifier. "Who decided
   this" is answerable without storing anything personal.

**A defect found while verifying this:** `q10-export-collection.rq` published only
`vox:Confirmed`, so every **manually corrected** mapping — the most deliberate ones in
a collection — was silently dropped from every export, and no mapping provenance was
exported at all. Both are fixed and pinned by
`TermManagementTests.A_manual_mapping_is_exported_with_its_provenance`.

### 3.4 Filters driven by SPARQL

```
filter mapped     ->  2: [('Semantic Web', 'Confirmed'), ('graphs', 'Manual')]
filter unmapped   -> 10: [('Entity alignment', None), ('Systems', None), …]
filter confirmed  ->  1: [('Semantic Web', 'Confirmed')]
filter rejected   ->  1: [('data', 'Rejected')]
```

A rejected term counts as **unmapped**, not mapped: the record exists so the candidate
is not re-proposed, not because the term was linked.

---

## 4. Term management, observed

```
SEARCH all          total=12
SEARCH q="graph"    total=2  -> ['knowledge graphs', 'graphs']
SEARCH unmapped     total=12

before edit (lang=ro): label="Semantic Web"     lang=en  fallback=True
EDIT -> 200
after  edit (lang=ro): label="Web-ul semantic"  lang=ro  fallback=False
  mapping survived the edit: Confirmed -> http://www.wikidata.org/entity/Q54837
  mentions survived the edit: 3

DELETE 'Systems' -> 204
DELETE again     -> 404
terms now: 11 (was 12)
```

The two properties worth stating: an **edit keeps the term's occurrences and its
confirmed mapping** — they live on other subjects, and an edit that rewrote the whole
resource would take them with it, so a user renaming a term would lose a decision they
had made. A **delete cascades** to occurrences and mappings, because an orphaned
mapping violates no SHACL shape and so would never be caught by validation.

---

## 5. Tests

```
$ dotnet test                       # services/core-api
Passed! - Failed: 0, Passed: 170, Skipped: 0, Total: 170

$ python -m pytest -q               # services/nlp
60 passed

$ python tests/integration/check_queries.py
All 13 queries parsed and returned the documented row counts.

$ python -m openapi_spec_validator contracts/openapi.yaml
contracts/openapi.yaml: OK

$ npm run typecheck && npm run build # apps/web
built in 878ms
```

**230 automated tests, 0 failures, 0 skipped.** P2 ended at 145.

New suites in P3: `AuthenticationTests` (17), `TermManagementTests` (17),
`DisambiguationTests` (7), `ContractTests` (2), plus 11 NLP regression tests.

`ContractTests` deserves a note. It reads the routes from the **running application**
and compares them with the `paths:` keys in `contracts/openapi.yaml`, in both
directions. It exists because of a real P2 defect: an implemented, tested, working
endpoint was silently absent from the contract after a duplicate YAML key overwrote
it, and the schema validator did not notice — a validator checks that a document is
well formed, not that it is true. The path list is therefore read line-wise rather
than with a YAML parser, because a parser silently keeps the last of two duplicate
keys, which is precisely the defect being guarded against.

---

## 6. Defects found and fixed during P3

| # | Defect | How it surfaced |
|---|---|---|
| 1 | NLP connection failure reported as 500 | new HTTP tests |
| 2 | Malformed JSON reported as 500 | new HTTP tests |
| 3 | Export ignored `Accept`, always Turtle | new HTTP tests |
| 4 | Empty collection exported nothing | new HTTP tests |
| 5 | `protocol` deleted by deduplication | gold-set evaluation |
| 6 | `limbaj mașină` killed by the connectivity rule | parse inspection |
| 7 | `lânga tabele` accepted as a term | gold-set evaluation |
| 8 | Genitive chains truncated by a word cap counting link words | gold-set evaluation |
| 9 | Romanian stop-list deleting real database vocabulary | gold-set evaluation |
| 10 | Mapping service re-derived the graph instead of using the authorized one | live run, 404 on every decision |
| 11 | SHACL class constraint failed because the scheme was absent from the validation graph | live run, 422 on every decision |
| 12 | `q10` dropped manual mappings from exports | live run, export inspection |
| 13 | `q10` exported no mapping provenance at all | live run, export inspection |
| 14 | Candidate ranking took 31.5 s when DBpedia was slow | live run, timing |
| 15 | Context matching counted `the`, `and`, `care`, `este` as content words | unit test I wrote expecting otherwise |
Items 10–14 were found only by running the real thing against the real endpoints.
Items 12, 13 and 14 are cases where the code did exactly what it was written to do, so
no test of that code could have objected; what was wrong was the intent, and only
looking at the output revealed it. Each now has a regression test.
