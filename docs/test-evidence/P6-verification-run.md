# P6 — Integration, testing, security and quality assurance

Recorded 2026-12-18 against the running stack: Fuseki/TDB2, the NLP service, the Core
API on 8081 and the Recommendation API on 8082, all in Docker Compose on one developer
machine. Nothing in this document is estimated; every number was produced by a command
in this repository.

---

## 1. Totals

| Suite | Result |
|---|---|
| Core API (`dotnet test`) | **225 passed**, 0 failed, 0 skipped |
| Recommendation API (`dotnet test`) | **42 passed**, 0 failed |
| NLP service (`pytest -q`) | **60 passed** |
| End-to-end journeys (`tests/integration/e2e_journeys.py`) | **95 checks passed** |
| Security probes (`tests/integration/security_probes.py`) | **74 probes passed** |
| Recommendation end to end (`recommendation_e2e.py`) | **25 checks passed** |
| Linked data (`validate_linked_data.py`) | **36 checks passed** |
| SPARQL library (`check_queries.py`) | **26 queries** parse and return documented counts |
| Extension statics (`check_extension.py`) | **25 checks passed** |
| SHACL over ontology + both seed graphs | Conforms: True ×3 |
| OpenAPI (core and recommendation) | both valid |

**327 unit and service tests, 255 integration checks.** The P5 figure was 284 unit
tests; P6 added 43 — 19 for retraction, dereferencing and throttling, 2 for the scope
narrowing, 2 for export content, and 20 from existing suites extended as defects were
fixed.

---

## 2. Semantic issues (brief item 1)

### 2.1 Recomputing and retracting outdated inferences

Entailments are now marked, retracted and re-derived rather than accumulated.

- `vox:inferencesMaterializedAt` and `vox:inferencesStaleSince` record when a
  collection was last reasoned over and when its data last changed underneath that.
- `IRdfStore.DeleteInferredAsync` removes every triple that carries a reification
  naming the rule that produced it, plus the reification.
- `InferenceService.RefreshAsync` retracts, then materializes, then marks fresh.
- Every write path marks the collection stale: creating a concept, saving extracted
  terms, and deleting a concept.

Deletion **retracts** rather than marking, because an entailment whose premise is gone
is a false statement rather than a stale one.

Measured on a five-concept hierarchy:

| Step | Result |
|---|---|
| Before reasoning | r01 would add 4, r02 10, r03 1, r04 0 — 15 pending, 0 present, stale |
| Materialize | 15 derived, 2 rounds, 168 ms; 0 pending afterwards (fixed point) |
| Refresh again | **15 retracted, 15 derived** — idempotent, not cumulative |
| Delete the middle concept | 15 retracted, `reasoningStale: true`, 0 present |
| Re-reason | 10 derived (r01 3, r02 6, r03 1) — the edges through the deleted concept are gone |

### 2.2 Dereferenceable collection URIs

**Defect found.** Instance IRIs are minted as `{base}id/{localName}`, but the only
route was `/id/concept/{id}`. An IRI copied out of the published RDF returned 404 at
its own path — the one address a linked-data consumer will try.

Fixed by adding `/id/{localName}`, which resolves any published identifier at the path
its IRI actually has, dispatching on kind; `/id/collection/{id}` was added as the typed
alias beside the existing concept one. Verified: both kinds serve HTML, Turtle,
JSON-LD and RDF/XML, each with the right `Content-Type`.

`q24-public-collection-description.rq` is the allow-list for a published collection,
measured at 45 triples on the seed collection. It deliberately omits `dcterms:creator`
(publishing a vocabulary says the vocabulary is public, not who made it, and the same
pseudonym across two collections would link them) and `vox:inGraph` (which would hand
a reader the argument needed to scope a SPARQL query at it).

### 2.3 Asserted versus inferred

A derived relation carries a reified `rdf:Statement` with `vox:inferredBy` naming the
rule. `q22` emits those reifications alongside the relations, the HTML page marks a
derived relation with a link to the rule, and the graph view draws it dashed.

`vox:inferredBy` is attached to the statement rather than to the concept because its
domain is `rdf:Statement`: putting it on the concept would assert something false.

**Defect found.** `q10`, the collection export, was an allow-list naming `skos:broader`
and `skos:related` only. Every export therefore dropped every `skos:narrower`, every
transitive edge and every marking: a recipient got the asserted hierarchy with no way
to tell that anything had been computed — the opposite of distinguishing the two.
Fixed; an export now carries the derived relations and their markings.

### 2.4 Two further defects found while doing the above

**A concept could not be created under a parent in its own collection.** SHACL
validated the payload merged with the collection description alone, so a
`skos:broader` pointing at an existing sibling failed `sh:class skos:Concept` — the
neighbour's type triple was in the store but not in the graph SHACL was shown. Fixed by
admitting exactly what `ConceptShape` asks of a node it targets (its type, its
`skos:prefLabel`s and its `skos:inScheme`s) and nothing that recurses. A reference to
an IRI that is not a stored concept is still refused.

**Deleting a concept left dangling references, and reasoning resurrected it.**
`DeleteConceptAsync` cleaned the concept's own triples, occurrences and mappings, but
not `?other skos:broader|skos:related <concept>`. Verified live before the fix: two
lines still pointed at the deleted concept and r03 derived a fresh statement about it.
Fixed with a fourth DELETE branch. Verified after: 0 dangling references, not
resurrected by re-reasoning.

---

## 3. End-to-end testing (brief item 2)

`tests/integration/e2e_journeys.py` — **95 checks, all passing, 12.8 s**. All eight
named journeys, each on its own fresh account so a failure in one does not cascade:

registration and authentication · extension extraction · vocabulary and collection
management · semantic mapping and disambiguation · personalized recommendations ·
knowledge-graph exploration · public sharing and RDF export · Romanian and English
localization.

The script asserts shapes rather than assuming them, and several assumptions were wrong
and had to be corrected against the real API: collections, terms and topics return bare
JSON arrays; collection entries are keyed `uri`, not `id`; extracted terms use `label`,
not `text`; saving requires each term to carry its `language`; mapping decisions take
`targetUri` and `status`; visibility takes lowercase `"public"`; recommendations carry
`signals` whose contributions sum to the score — which the script now checks.

---

## 4. Security validation (brief item 3)

`tests/integration/security_probes.py` — **74 probes, all passing, 15.4 s**, in seven
groups: authentication, authorization and cross-user isolation, XSS, SPARQL injection,
SSRF, private-resource disclosure, and rate limiting, input validation and secrets.

Among them: anonymous refusal on 7 protected routes; malformed, empty, forged and
`alg:none` tokens; a genuine token with its subject swapped (401, so the signature
covers the claims); 7 read and 7 write cross-user attempts, all 403 or 404; 6 XSS
payloads; 5 SPARQL payloads across 3 surfaces; SSRF probes including `file://`,
`169.254.169.254`, the Fuseki update endpoint and `gopher://`; disclosure across 4
representations and 2 resource kinds; and identifier-enumeration timing equality.

### 4.1 One genuine gap: no rate limiting

25 failed sign-ins in 8.2 seconds were all answered 401. Fixed with two limiters:

- A **per-address fixed window** (600 requests a minute), placed after CORS and before
  authentication so a flood is shed before it costs a signature check.
- A **per-identifier sign-in counter** (10 failures in 5 minutes), checked *before* the
  password is verified, because PBKDF2 at 600,000 iterations is itself a
  denial-of-service lever. Registration shares the counter, since its 409 is otherwise
  an unlimited account-existence oracle. Failures are counted for identifiers that do
  not exist, so a throttled answer never reveals that one does.

Verified after the fix: 15 of 25 repeated failed sign-ins refused with 429 in 3.4 s,
and a 429 now carries `Retry-After` (observed: `Retry-After: 292`) as well as the wait
in its body. A correct password clears the count; one identifier being throttled does
not throttle another.

### 4.2 Two probe findings that were the probe's fault, not the code's

Both are recorded because a false positive that is quietly deleted is a false positive
that comes back.

- **"XSS"**: the payloads are correctly escaped. The probe's regex
  `<[^>]*\son\w+\s*=` was matching inside an attribute *value*. Rewritten to parse the
  document with html5lib and ask which elements and `on*` attributes a browser would
  actually create.
- **"SPARQL endpoint exposed"**: anonymous requests to unknown paths return 401 because
  the fallback authorization policy covers every unmatched route — it fails closed.
  With a valid token, `/vox/query`, `/sparql`, `/api/v1/sparql`, `/vox/update`,
  `/$/server` and a nonsense path all return 404. The probe now uses a token and
  compares against a nonsense-path baseline.

Two further probe expectations were corrected rather than the code: preference weights
are clamped to [0,1] and the response echoes the clamped value, so the caller is told;
and the `.env.example` secret heuristic was flagging the placeholder signing key, the
Fuseki service URLs and a token *lifetime* in minutes.

---

## 5. Extraction accuracy (brief item 4)

`tests/integration/evaluate_extraction.py`, 4 documents, **133 annotated terms**
(104 core, 29 named entities), every one verified to occur literally in its fixture.

| Scope | P@10 | P@20 | R@20 | F1@20 | R(all) |
|---|---|---|---|---|---|
| All | 0.750 | 0.688 | 0.483 | **0.563** | 0.735 |
| English | 0.750 | 0.775 | 0.467 | 0.582 | 0.709 |
| Romanian | 0.750 | 0.600 | 0.499 | 0.543 | 0.762 |

**The brief asked for a larger, independently annotated dataset. That was not done, and
the figures above should be read accordingly.**

The gold set has one annotator — the same assistant that wrote the extractor — so there
is no inter-annotator agreement figure, which is the standard evidence that a gold set
is not one party's taste. Two things limit the circularity: every gold term must occur
literally in the excerpt, enforced by the harness, so the annotation cannot drift into
invented terminology; and the annotation was written from the page text before looking
at what the extractor returns. Neither makes it independent.

Obtaining a genuinely independent set means taking a published keyphrase corpus
(Inspec, SemEval-2010 and KP20k are the usual ones) from a third-party distribution.
That is a download of third-party data, which this session's operating rules place
outside what may be fetched without being asked. It is also a domain shift worth
stating in advance: those corpora are scientific abstracts, not web pages, so a figure
from them measures something adjacent to what VoX does rather than the same thing.

**Treat these numbers as a regression baseline — "did this change make extraction
better or worse" — and not as evidence of absolute quality.**

---

## 6. Performance and concurrency (brief item 5)

`tests/integration/performance.py`. One machine, one process per service, a few
thousand triples. These are measurements of this stack, **not a benchmark**, and should
not be quoted as throughput.

### 6.1 Read latency, 15 sequential calls each, warm-up excluded

| Endpoint | median | p95 |
|---|---|---|
| `/health` | 27 ms | 49 ms |
| list collections | 7 ms | 24 ms |
| list terms (13 concepts) | 13 ms | 33 ms |
| search terms | 12 ms | 15 ms |
| topic catalogue | 12 ms | 25 ms |
| knowledge graph | 15 ms | 16 ms |
| inference status | 27 ms | 60 ms |
| export Turtle | 1045 ms → **see 6.3** | |
| public concept page, HTML | 2552 ms → **76 ms** after 6.3 | 94 ms |
| public concept page, Turtle | 2532 ms → **73 ms** after 6.3 | 97 ms |
| public collection page | 160 ms → **65 ms** | 85 ms |
| recommendations | 37 ms | 55 ms |

### 6.2 Reasoning against hierarchy size

A chain, which is the worst case for transitive closure: *n* concepts entail O(n²)
transitive edges.

| Concepts | Derived | Rounds | Server time | Pending after |
|---|---|---|---|---|
| 5 | 24 | 2 | 137 ms | 0 |
| 10 | 99 | 2 | 152 ms | 0 |
| 20 | 399 | 2 | 307 ms | 0 |
| 40 | 1599 | 2 | 1004 ms | 0 |

Quadratic in the derived triples, as the closure requires; always two rounds, and a
fixed point every time.

### 6.3 Three performance defects found and fixed

**(a) Dereferencing cost grew with the number of published collections, not with the
resource.** The public read scope is *every* published graph, and the whole of `q22`
ran against all of them at once. Measured at 203 published collections:

| | q22 over all public graphs | q22 over the one graph holding the concept |
|---|---|---|
| Time | **2533 ms** | **22 ms** |
| Output | 11 559 bytes | 11 559 bytes — identical |

Fixed by resolving the concept's own graph first with a single bound triple pattern
(`q25`), then narrowing through `GraphScope.Restrict`, which intersects with the public
scope and therefore can only ever remove graphs. A published collection needs no lookup
at all: the catalog already maps it to its graph.

**(b) and (c) Two SPARQL cross products.** Emitting the relation kinds as sibling
OPTIONALs joins them, so their solutions multiply and CONSTRUCT then collapses the
duplicates back into the same few hundred triples — correct output, catastrophic cost.

Export, before and after rewriting the relations as a UNION:

| Concepts | Derived | Before | After |
|---|---|---|---|
| 1 | 0 | 13 ms | 17 ms |
| 5 | 12 | 33 ms | 24 ms |
| 13 | 36 | 527 ms | 32 ms |
| 25 | 72 | **5040 ms** | **46 ms** |
| 49 | 144 | — | 109 ms |

Concept page, after (a) and the same UNION rewrite in `q22`:

| Relations | Before (a) | After |
|---|---|---|
| 0 | 67 ms | 76 ms |
| 4 | 283 ms | 66 ms |
| 12 | 1605 ms | 68 ms |
| 24 | **5036 ms** | **101 ms** |
| 48 | — | 192 ms |

Defect (b) was introduced in this phase by §2.3's export change and caught by the
measurement in the same phase; (a) and (c) predate it.

### 6.4 Concurrency

| Scenario | Result |
|---|---|
| 12 users × 10 reads | 120 requests in 0.32 s (381 req/s observed), median 27 ms, p95 48 ms |
| Cross-user leakage under load | **none** — every response held only the caller's own collection |
| 8 writers × 5 concepts into one collection | 40 writes in 3.83 s, median 764 ms, p95 810 ms |
| Lost updates | **none** — all 40 accepted writes are in the store |
| 5 concurrent refreshes of one collection | 143 entailments present, 0 pending — the same as an uncontended run |

No correctness problem was observed under load. Writes are slow because each one
describes the collection, validates against SHACL, inserts and then marks the
collection stale; that is a cost, not a defect, and it is recorded rather than tuned.

---

## 7. UI, accessibility and localization (brief item 6)

Reviewed in Chrome against the production build. Five screenshots in
`docs/test-evidence/P6-screenshots/`.

### 7.1 Defects found and fixed

1. **The sign-in screen had no translations at all and no language switch.** The first
   screen a Romanian speaker saw was English, and it became Romanian only after they
   had signed in — the one screen where the choice cannot be read from an account was
   the one screen offering no way to make it. Localized, with the switch beside the
   heading (`01-signin-ro-throttled.jpg`).
2. **The entity-linking review screen used no `t()` anywhere** — a core feature,
   English only. Localized, 20 keys.
3. **The filter name in the term count rendered as its own message key**, so a filtered
   list read "· terms.filterUnmapped" in both languages.
4. **The term count hard-coded English pluralization** (`n + " term" + (n === 1 ? "" :
   "s")`), which leaves Romanian with a form it does not have. Replaced with a
   three-form plural rule: one *termen*, four *termeni*, twenty *de termeni*
   (`03-terms-plural-ro.jpg`).
5. **The collection list showed each collection as its opaque local name.** The API
   never returned a title, so a user made to supply one in two languages was shown
   neither and could not tell two collections apart. Added `q26`, a second scoped
   query, rather than copying the title into the catalog where it would be a second
   source of truth (`02-collections-titled-ro.jpg`).
6. **The reasoning panel could not show that entailments were out of date.** It
   answered only "what would reasoning add", so a collection whose entailments had been
   retracted by an edit looked identical to one that never needed any — and when
   nothing was pending it offered no way to re-run. Observed live: `stale: true`,
   `pendingTotal: 0`, 12 stored entailments, no button. Now shows what is stored, when
   it last ran, a warning, and a refresh (`04-reasoning-stale-ro.jpg`).
7. **The knowledge graph drew its centre node in a different language from its
   neighbours.** The API returned no label for the centre, so the client reused the one
   it was holding from the term list, which has its own language selector. The graph
   endpoint now resolves it (`05-knowledge-graph-ro.jpg`).
8. **The header could not wrap**, so on a narrow screen the whole page scrolled
   sideways; and long identifiers, being single unbreakable tokens, set the page's
   minimum width. Both fixed, plus horizontal scrolling for tables under 680 px.
9. **The active navigation tab was styled but not announced.** Added
   `aria-current="page"`; verified in the DOM.

### 7.2 What is in place

`role` on 36 elements, 36 `<label>`s, `aria-live` on 2 regions, `aria-label` on 8,
`:focus-visible` styling, `role="alert"` on every error notice, the knowledge-graph SVG
carrying `role="img"` with a label and keyboard-reachable nodes. No animation anywhere,
so `prefers-reduced-motion` has nothing to suppress.

### 7.3 What was not verified

- **Responsive rendering below 1552 px.** Chrome in this environment refused to resize
  the window smaller, so the breakpoint behaviour was reasoned about from the one media
  query rather than rendered. There is only one breakpoint.
- **The extension in a browser.** `chrome://extensions` is closed to this automation
  and the attempt is recorded. In its place: 25 static checks
  (`tests/integration/check_extension.py`) covering the manifest, permissions, CSP,
  locale parity for both `_locales/` and the popup's own dictionary, every key the
  markup asks for, and the absence of inline and remote script; the HTTP exchange the
  extension performs is covered by journey 2 of the end-to-end script; and
  `docs/test-evidence/P6-extension-manual-test.md` is an explicit eight-step procedure
  for the part that needs a person.

---

## 8. Remaining limitations

Carried forward honestly rather than closed.

- **Reasoning is manual per collection.** Staleness is detected and flagged; nothing
  recomputes automatically.
- **Retraction is lossy in one case.** A hand-asserted triple identical to a derived
  one is removed and re-derived: the fact survives, the human attribution does not.
- **The sign-in throttle is in memory.** It does not survive a restart and is not
  shared between instances — a brake on guessing, not a guarantee.
- **The per-address limiter is meaningless behind a proxy** until forwarded headers are
  configured; without them every request appears to come from the proxy.
- **IRIs resolve only where the base URI is the service's own address.** Locally the
  base is `https://example.org/vox/` while the service listens on `127.0.0.1`.
- **API error text and NLP messages are not localized.** The interface is fully
  Romanian; a failed sign-in still reports in English inside it, visible in
  `01-signin-ro-throttled.jpg`. Localizing them means negotiating the language of
  problem bodies, which is a larger change than P6 should make.
- **Search is diacritic-sensitive.** SPARQL 1.1 has no normalization function;
  `baza` does not match `bază`.
- **Extraction accuracy is not independently annotated** — see §5.
- **Only one responsive breakpoint**, and it was not rendered — see §7.3.
- **The extension has not been run in a browser** — see §7.3.
- HTML was validated with html5lib in strict mode rather than the W3C Nu validator, and
  Schema.org types against the published type list rather than Google's Rich Results
  Test.
