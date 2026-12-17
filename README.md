# VoX — Web Vocabulary Extractor

Turn the pages you read into a personal, multilingual vocabulary whose terms are
linked to real entities in public knowledge bases.

Developed for the **Web Application Development (WADe)** course at the Faculty of
Computer Science, Alexandru Ioan Cuza University of Iași, 2026–2027.

## What it does

You are reading documentation about the Semantic Web. VoX extracts the terms that
matter — "knowledge graph", "linked data", "interogare SPARQL" — identifies the
language, proposes matching entities from Wikidata and DBpedia with a reason for each
suggestion, and lets you confirm or reject them. The result is stored as RDF, queried
with SPARQL, and can be exported or shared as Linked Data.

A term is not the same thing as the entity it denotes. VoX never asserts that it is:
a proposed match is a candidate until a person confirms it.

## Status

**Phases P0 and P1 are complete.** The semantic foundation works end to end: RDF is
stored persistently in Apache Jena Fuseki, SHACL validates every write, ten SPARQL
queries drive real endpoints, and entity lookup against Wikidata and DBpedia is live.

The browser extension, the NLP service, the dashboard and the recommendation
microservice are **not built yet** (phases P2–P4).

See `docs/requirements-matrix.md` for the per-requirement status, and
`docs/test-evidence/P1-integration-run.md` for the recorded transcript behind it.

## Running it

Requires Docker and Docker Compose.

```bash
cp .env.example .env          # adjust CORE_API_HOST_PORT if 8080 is taken
docker compose up -d
bash scripts/load-semantic-assets.sh
```

Then:

```bash
curl http://127.0.0.1:8081/health
curl "http://127.0.0.1:8081/api/v1/collections/web-knowledge/terms?lang=ro"
curl "http://127.0.0.1:8081/api/v1/candidates?term=knowledge%20graph&lang=en"
curl "http://127.0.0.1:8081/api/v1/collections/web-knowledge/export?format=turtle"
```

The last of those returns the collection as Turtle; `format=jsonld`, `ntriples` and
`rdfxml` also work.

### Tests

```bash
# .NET: unit and integration. Integration tests skip, visibly, without a triple store.
dotnet test services/core-api/Vox.CoreApi.slnx

# Semantic assets, without needing Docker:
python -m venv .venv-tools && ./.venv-tools/Scripts/pip install pyshacl==0.40.2
./.venv-tools/Scripts/python tests/integration/check_queries.py
./.venv-tools/Scripts/python -m pyshacl -s semantic/shapes/vox-shapes.ttl \
    -df turtle -sf turtle -a semantic/seed/demo-collection.ttl
```

## Layout

```
semantic/      the heart of the project
  ontology/      the VoX vocabulary — only terms SKOS and friends do not already have
  shapes/        SHACL shapes, enforced before every write
  queries/       ten versioned SPARQL queries, each with its expected result
  seed/          demo collection with verified Wikidata and DBpedia identifiers
services/
  core-api/      ASP.NET Core 10 + dotNetRDF. The only writer to the graph
infra/fuseki/    Apache Jena Fuseki 6.1.0 on TDB2, built from the official distribution
contracts/       OpenAPI 3.1 description of what is actually implemented
docs/            architecture, spike findings, requirements matrix, test evidence
```

## Design commitments

- **RDF is the source of truth**, not an export format. Data survives container
  destruction; the gate is recorded in `docs/test-evidence/`.
- **SPARQL drives features.** Every read endpoint is served by a file in
  `semantic/queries/`, not by a hand-rolled query in a controller.
- **One writer.** Only the Core API holds the SPARQL Update endpoint; other services
  are configured with the query endpoint alone.
- **Nothing is asserted without evidence.** Every external identifier in this
  repository was verified against the live endpoint; none was invented.
- **Outages are reported, not disguised.** A knowledge base that times out is shown as
  unavailable, never as "no results".
- **Personal data stays out of the graph** — enforced by SHACL, not by convention.

## Licensing

Code is MIT (`LICENSE`). Project-originated data — the vocabulary, shapes, queries and
seed — is CC BY 4.0 (`DATA-LICENSE.md`). Third-party data keeps its own licence;
Wikidata is CC0, DBpedia is CC BY-SA and its abstracts are stored only as short
attributed quotations. See `THIRD-PARTY-NOTICES.md`.

## Team

- **Motelica Sandu** — MISS22
- **Avram Tudor-Nicolae** — MISS21

Individual contributions are recorded in the project wiki and are written by the
members themselves.
