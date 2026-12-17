# P4 verification run

Recorded 2026-12-17 on the development stack (Docker Compose: `vox-fuseki`,
`vox-nlp`, `vox-core-api` on 8081, `vox-recommendation-api` on 8082).

Every figure below is copied from a command's output. Nothing here is estimated.

## Automated suites

| Suite | Command | Result |
|---|---|---|
| Core API | `cd services/core-api && VOX_TEST_FUSEKI_QUERY=… VOX_TEST_FUSEKI_UPDATE=… dotnet test` | **182 passed, 0 failed, 0 skipped** |
| Recommendation API | `dotnet test services/recommendation-api/tests/…` | **42 passed, 0 failed, 0 skipped** |
| NLP | `cd services/nlp && python -m pytest -q` | **60 passed** |
| SPARQL query gate | `python tests/integration/check_queries.py` | **All 17 queries** parsed and returned the documented row counts |
| OpenAPI — Core | `python -m openapi_spec_validator contracts/openapi.yaml` | **OK** (0.4.0-P4) |
| OpenAPI — Recommendation | `python -m openapi_spec_validator contracts/openapi-recommendation.yaml` | **OK** (0.1.0-P4) |
| Gold-set audit | `python tests/integration/evaluate_extraction.py --audit-only` | all **133** annotated terms occur in their fixtures (4 files) |
| Dashboard | `cd apps/web && npm run typecheck && npm run build` | clean; built in 904 ms, 248.58 kB JS |
| Extension | `node --check` on 4 scripts | all ok |

Total automated tests across the repository: **284**.

## End-to-end, over real HTTP

`python tests/integration/recommendation_e2e.py` drives both running services the way
a client does — the Core API to register, declare preferences and record feedback, the
Recommendation API to rank. It writes nothing directly to the triple store.

**All 25 checks passed.** Abridged transcript:

```
Preconditions
  ok    the Core API is healthy
  ok    the Recommendation API is healthy
  ok    the public candidate pool is loaded (20 concepts)

5. A user with no interaction history still gets results
  ok    a brand-new account is reported as a cold start
  ok    the strategy says so: 'cold-start: ranked by how widely attested each concept is'
  ok    and it still returns results (10)
  ok    with every personalised signal weighted at zero, honestly

1. Different profiles receive different recommendations
    data-systems profile  -> ['Database index', 'Database transaction', 'Relational database']
    language-tech profile -> ['Information retrieval', 'Machine learning', 'Named-entity recognition']
  ok    both profiles get recommendations
  ok    and their top results do not overlap at all
  ok    the data-systems profile is served data-systems concepts

2. Changing preferences changes the ranking
    before (data systems)    -> ['Database index', 'Database transaction', 'Relational database']
    after  (trust and access)-> ['Cross-site scripting', 'Public-key cryptography', 'Web accessibility']
  ok    the ranking changed when the declared interest changed
  ok    and now follows the new interest

3. Feedback influences later recommendations
    dismissed pub-xss
    liked     pub-public-key-cryptography
  ok    the dismissed concept is gone from later recommendations
  ok    and so is the liked one -- a recommendation should be something new
  ok    both are counted as suppressed (2)
  ok    the behaviour signal is now active: 'hybrid over content + profile + behaviour'
  ok    and carries weight in the hybrid

4. Recommendations are derived from real semantic data
  ok    each recommendation names a real concept IRI
  ok    filed under a real concept scheme from the store
  ok    and decomposes into its per-signal scores
  ok    the score equals the sum of its weighted signals (0.5703 vs 0.5703)
  ok    every recommendation carries a human-readable reason

Isolation
  ok    another account does not inherit this one's profile
  ok    and sees only the public pool (20 of 20)
  ok    an unauthenticated request is refused (401)

Performance
    5 requests: min 20 ms, median 22 ms, max 40 ms
```

## Measured performance

Latency of `GET /api/v1/recommendations?limit=10`, wall-clock from the client,
including HTTP:

| Run | min | median | max |
|---|---|---|---|
| First e2e run of the session | 41 ms | 46 ms | 51 ms |
| Second run (warm) | 20 ms | 22 ms | 40 ms |
| Third run | 53 ms | 95 ms | 104 ms |

All three runs are listed rather than the best one. The spread across runs is wider
than the spread within a run, which says the variance is environmental — a developer
machine also running Fuseki, two .NET services and a container runtime — not a
property of the ranking. **Treat ~20–105 ms as the observed range, not 22 ms as "the"
figure.** No load testing was done, and no claim is made about behaviour under
concurrency.

The service's own `elapsedMilliseconds` — SPARQL plus ranking, excluding HTTP — was
**22–99 ms** across these runs, over a pool of 20 candidates with up to 55 feature
rows.

One figure is worth recording because it is a *before*: while the owner IRI was being
bound into the wrong kind of SPARQL placeholder, a request considered **289**
candidates and took **4,932 ms**. The fix made it 50× faster as a side effect; the
reason it mattered was not speed (see below).

## The authorization defect this phase found and fixed

`SparqlParameters.Apply` used dotNetRDF's `SetUri`, which replaces `@token`
placeholders, where the query used a `?owner` **variable**. The variable stayed free,
so `q11` matched every row in the catalogue, and one user's recommendations included
another user's collection: a cross-user data leak, visible in the response as
`[P3 demo vocabulary]` appearing for an unrelated account.

Fixed by binding with `SetVariable` and a `CreateUriNode`, matching the Core API's
tested implementation. Pinned by
`A_users_candidate_pool_is_their_collections_plus_the_public_taxonomy_only`, which
asserts the pool is exactly 20 for an owner with no collections and records the 289
figure in a comment so the regression is recognisable if it returns.

## Dashboard, verified in a browser

Chrome reached the Vite dev server this phase (it could not in P2/P3), so these are
real screenshots of the running dashboard, not mock-ups. All four are in
`docs/test-evidence/P4-screenshots/`.

| File | What it shows |
|---|---|
| `01-recommendations-hybrid.jpg` | Recommendations under a declared Semantic Web interest plus one like: strategy banner "hybrid over content + profile + behaviour", "20 concept(s) considered, 1 already acted on and left out, ranked in 28 ms", per-signal bars |
| `02-profile-preferences.jpg` | The profile screen loading weighted preferences back out of RDF (Semantic Web 0.9, English) |
| `03-ranking-after-preference-change.jpg` | The same account after moving its interest to Trust and access: Web Ontology Language falls 0.650 → 0.448, its profile contribution 0.278 → 0.075, and the explanation changes to "Outside the topics you declared" |
| `04-score-decomposition.jpg` | The expanded breakdown: `content 0.545 × 0.50 = 0.273`, `profile 0.250 × 0.30 = 0.075`, `behaviour 0.500 × 0.20 = 0.100`, summing to the displayed 0.448 |

The last one is the explainability evidence: the headline score is the sum of the
parts shown beneath it, so a user can check it by hand.

Both proxy paths were also exercised directly, because the dashboard's requests go
through them:

```
token obtained through the /api proxy: 372 chars
--- PUT preferences through /api proxy ---
{"topics":[{"topic":"https://example.org/vox/id/topic-semantic-web","weight":0.9}],"languages":["en"]}
--- GET recommendations through /rec proxy ---
strategy : hybrid over profile
considered: 20 | suppressed: 0 | 24 ms
  0.9250  JSON-LD  [Semantic Web]
  0.9250  SPARQL  [Semantic Web]
  0.9250  Web Ontology Language  [Semantic Web]
--- POST interaction through /api proxy ---
  interactions -> 201
```

## Defects found and fixed during P4

| # | Defect | How it was found | Fix |
|---|---|---|---|
| 1 | `?owner` left unbound, leaking another user's collection into recommendations | noticed `[P3 demo vocabulary]` in a test account's results | `SetVariable` instead of `SetUri`; regression test |
| 2 | A liked concept returned at the top of its own recommendation list | reading the output of a feedback run | suppress everything engaged with, not only dismissals |
| 3 | `100 %` with a space in an explanation shown to users | seen in a dashboard screenshot | append `%` explicitly; `P0` renders `n %` in *every* culture, the invariant one included — the earlier "use InvariantCulture" fix was based on a wrong assumption and did nothing |
| 4 | SHACL rejected the public taxonomy (`dcterms:creator` required) | running pySHACL on the new seed | added `dcterms:creator id:vox-project`, a `prov:Agent` so no account can own it |
| 5 | SHACL rejected `vox:preferredLanguage` typed as `xsd:language` | first write through the new endpoint | write a plain literal; the P1 shape uses `sh:in ("en" "ro")` with `sh:maxCount 1` |
| 6 | Documented query row counts were wrong (q15 51→55, q14 29→28) | the query gate failing | corrected the headers to the measured values |
| 7 | Contract test failed: three new routes absent from `openapi.yaml` | the Core API suite | documented them; the test exists because P2 shipped an endpoint missing from the contract |

Numbers 1 and 2 are the ones that mattered. The rest are the kind of thing the gates
are there to catch.

## Not done

- **No offline accuracy evaluation.** There is no ground-truth set of correct
  recommendations for this vocabulary. A precision figure would be invented, so none
  is given. The evidence offered is behavioural, above.
- **The ranking weights and the 30-day half-life are not calibrated.** They are
  reasoned defaults, published at `/api/v1/recommendations/method` so they can be
  inspected and argued with.
- **The candidate pool is small** (20 public concepts plus whatever the caller owns).
  Popularity over 20 concepts is a coarse statistic; the cold-start ranking in
  particular would behave differently at scale.
