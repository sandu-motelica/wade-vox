# Extraction flow

How a page becomes vocabulary, and where the decisions are made.

## The path

```
┌──────────────┐  click   ┌──────────────┐  HTML    ┌──────────────┐
│  Web page    │─────────▶│  Extension   │─────────▶│  Core API    │
│  (untrusted) │          │  popup       │          │              │
└──────────────┘          └──────────────┘          └──────┬───────┘
                                 ▲                          │ blocks
                                 │ candidates               ▼
                                 │                   ┌──────────────┐
                                 └───────────────────│ NLP service  │
                                      terms          │ spaCy en/ro  │
                                                     └──────────────┘
                          user reviews and selects
                                 │
                                 ▼  chosen terms
                          ┌──────────────┐  SPARQL Update  ┌──────────┐
                          │  Core API    │────────────────▶│  Fuseki  │
                          │  SHACL gate  │                 │  TDB2    │
                          └──────────────┘                 └──────────┘
```

Two round trips, not one. `POST /api/v1/extract` analyses and returns a proposal
without storing anything; `POST /api/v1/collections/{id}/terms` stores the subset the
user kept. Nothing a page contains becomes vocabulary without a person choosing it,
the same principle that keeps an entity mapping a candidate until someone confirms it.

## Where each decision is made, and why there

**Capture happens in the page.** `capture.js` is injected on an explicit click under
the `activeTab` permission, so the extension has no standing access to any site:
permission is granted by the user's click, for that tab, at that moment. The script
reads markup and returns a string. It evaluates nothing, follows nothing, and sends
nothing. The popup receives the result and decides what to do with it.

**Parsing happens in the Core API, not the extension.** Two reasons. The rules for
what counts as content are a product decision that must apply identically however a
page arrives, including from a future bookmarklet or server-side fetch. And the parse
must happen somewhere inert: AngleSharp is configured with no requester at all, so a
captured page cannot make the server fetch anything. A page carrying
`<img src="http://internal-host/...">` is parsed as text and nothing is requested,
which is what rules out server-side request forgery through a capture.

**The NLP service receives text blocks, never a URL.** It cannot fetch anything, holds
no credentials, and is not configured with the triple store's address. "The Core API
is the only writer" is therefore structural: the NLP service has nothing to write to.

**Scoring happens in the NLP service, with the weights in one place.** There are six signals:
frequency (0.29, logarithmic), position (0.14), structure (0.24), specificity (0.20),
distribution (0.09), recognised entity (0.04). Their weights sum to 1.0, which is asserted at import time. Each term's score parts
are returned, and the explanation shown to the user is generated from those same
numbers, so the explanation cannot describe a rule that is no longer in force.

**Validation happens before the write, on the merged graph.** The payload is merged
with the collection's stored description before SHACL runs, because a concept's shape
requires its scheme to be typed as `skos:ConceptScheme` and the payload alone does not
carry that triple. If validation fails, nothing is written at all.

## What the parser discards

Removed outright: `script`, `style`, `noscript`, `template`, `svg`, `canvas`, `iframe`,
`object`, `embed`, `nav`, `header`, `footer`, `aside`, and every form element:
`form`, `input`, `select`, `textarea`, `button`, `label`. A page's search box must not
become vocabulary, and a password field must never be read at all.

Removed by class, id or role: advertisements, banners, cookie and consent notices,
paywalls, newsletter prompts, navigation and breadcrumbs, sidebars, widgets, social and
sharing bars, comment threads, pagination, screen-reader-only text, and the MediaWiki
furniture (`mw-editsection`, `catlinks`, `printfooter`, `vector-*`).

Removed because they are invisible: `[hidden]`, `[aria-hidden=true]`, and inline
`display:none` / `visibility:hidden`.

Removed because they are citations: `sup.reference` and friends, plus bracketed
reference numbers that survive as plain text. Encyclopedia references sit inside the
sentence, so the number glues to the preceding word; `limbajul D[4` and
`acțiuni ș.a.m.d.[5` were both extracted as terms before this was added.

**Kept even when it looks like boilerplate**: an element whose class matches a
boilerplate marker but which holds more than half the document's text. A page whose
article lives in `<div class="widget-content">` must not lose its text to a name.

Measured on real pages, this keeps 2.3%–7.6% of the HTML as text.

## Language detection

A hand-written classifier rather than a library, because the general packages are
trained on well-formed prose and do badly on the short, heading-heavy text a web page
produces, and they handle diacritics inconsistently, which is the signal that
separates Romanian from everything else.

Three independent signals: Romanian diacritics (rate-limited, so one stray `â` in an
English page cannot outvote fifty English function words), closed-class function words,
and Romanian morphology. The third is what recognises Romanian that has lost its
diacritics, which is common on real pages and the usual failure of naive detectors.

The page's own `lang` attribute is a **hint, not the truth**. Pages are mislabelled
often enough (a Romanian article on an English CMS declaring `lang="en"`) that
trusting it would route Romanian text through the English model, where it is
lemmatized into nonsense. The declaration wins only when the text itself is too short
or too ambiguous to decide, and the response always reports both.

## Romanian specifics

Three problems that do not arise in English, each solved with evidence rather than a
guess:

1. **Enclitic definite articles.** Romanian marks the article as a suffix:
   `graf`/`graful`, `grafuri`/`grafurile`. spaCy frequently leaves it attached, so
   `graful de cunoștințe` and `graf de cunoștințe` become two entries. A conservative
   suffix list, with a minimum length per suffix, folds them for matching only; the
   displayed label is always what the page wrote.

2. **Capitalisation defeating the lemmatizer.** `Baze` in a heading is lemmatized to
   `Baze`, while lower-case `baze` in running text correctly yields `bază`. Romanian
   plurals are irregular, so no suffix rule can repair it. Instead the document
   supplies the repair: each lower-case form is mapped to the lemma the model gave it
   *there*, and a capitalised token whose own lemmatization was a no-op borrows it.
   Nothing is guessed: a form is only rewritten when the page provides the evidence.

3. **No noun-chunk iterator.** spaCy has none for Romanian; `sent.noun_chunks` raises.
   The contiguous noun/adjective-run pass is therefore not a fallback bolted on
   afterwards: for Romanian it is the only pass that runs, and it is what captures
   genitive constructions such as `graf de cunoștințe` and `limbaj de interogare`.

Both the comma-below letters (`ș` U+0219, `ț` U+021B) and the legacy cedilla forms
(`ş` U+015F, `ţ` U+0163) occur on real pages, often within one document. They are
normalised to the comma-below forms so that one word is one term.

## Authorization

Each collection lives in its own named graph. A request's reads are restricted to the
graphs the caller owns by naming them as the SPARQL protocol's `default-graph-uri`
parameters, so the dataset a query runs against **is** the set of graphs that caller
may read.

This is not a filter applied to results. The store is configured with
`tdb2:unionDefaultGraph`, so an unscoped query sees every user's data merged together.
Filtering that afterwards would make one forgotten `FILTER` a cross-user data leak.
Measured on the running store: the same `COUNT` query returns 387 unscoped, 206 scoped
to one collection, and 0 scoped to a graph the caller does not own.

`IRdfStore` has no read method without a `GraphScope`, so the compiler asks for the
scope at every call site.

Ownership itself is held in a separate **catalog graph** containing nothing but
ownership edges, which solves an otherwise circular problem, since querying every
graph to discover which graphs you may query is exactly what authorization must not do.

### A trap worth recording

A graph named through `default-graph-uri` becomes the request's *default* graph and is
**not** also a named graph in that dataset. A query that both scopes this way and
matches `GRAPH <g> { ... }` matches nothing, silently, with no error.

`DescribeAsync` did both. It returned zero triples, so the concept scheme's type triple
was missing from the graph being validated, and every save failed SHACL validation with
a message about concepts not belonging to a scheme, pointing at the wrong thing
entirely. `DescribeScopingTests` pins the fix. No query in `semantic/queries/`
uses a `GRAPH` clause.
