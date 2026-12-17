# Annotation guide for the extraction evaluation set

## What this is

Four excerpts of real pages — two English, two Romanian — with the terms a reader
would plausibly keep in a personal vocabulary marked by hand. The excerpts are the
lead sections, copied verbatim from the captured pages; no text was written for them.

The point is to have a yardstick the extractor is not allowed to define for itself.

## Who annotated these, and the limitation that follows

One annotator: the assistant that wrote the extractor. There is no second annotator
and therefore **no inter-annotator agreement figure**, which is the standard way to
show that a gold set is not just one person's taste. Treat the numbers as a regression
baseline — "did this change make extraction better or worse" — and not as evidence of
absolute quality.

Two things reduce the obvious circularity:

- Every gold term is checked to occur literally in the excerpt, so the gold set cannot
  drift away from the page or contain invented terminology. The harness fails if one
  does not appear.
- The annotation was written from the page text, before looking at what the extractor
  returns for these fixtures.

## Inclusion rules

A term is included when it is a noun or noun phrase that:

- names a concept, technology, method or artefact the page is actually about, and
- a reader studying this subject would want in a glossary.

## Exclusion rules

- Function words, verbs, adjectives standing alone.
- Generic nouns carrying no domain meaning here: *thing*, *part*, *time*, *way*,
  *example*, *idea*, *use*, *set*, *number*.
- Person names. People are not vocabulary, and VoX keeps personal data out of the
  graph; organisations, systems and products are included.
- Dates, years, pure numbers.

## The two tiers, and why they are scored separately

**`core`** — domain terminology, the terms the extractor is expected to find and rank.
These drive precision, recall and F1.

**`named_entities`** — notable products, organisations and standards (*DBpedia*,
*Wolfram Alpha*, *Fortran*). They are valuable, because they are what links to
Wikidata, but most occur exactly once in the excerpt. A frequency-weighted scorer
cannot rank a single mention near the top, so folding them into the main score would
measure the wrong thing. They are reported as a separate coverage figure.

## Variants

Each term lists the surface forms that count as the same term: plural, articulated
Romanian forms, and the hyphenation the page uses. Matching is case-insensitive and
diacritic-insensitive, so `limbaj masina` matches `limbaj mașină`.

A system term also matches a gold term when it is that gold term with an article or
plural suffix the variants list, which is what `limbajul` → `limbaj` means here.
