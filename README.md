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

**The system runs with Docker Compose, locally or on a server; it is not deployed yet.** The
semantic foundation works end to end: RDF is stored persistently in Apache Jena Fuseki, SHACL
validates writes, 34 SPARQL queries drive real endpoints, four SKOS
reasoning rules derive what the data already entails, and entity linking against
Wikidata and DBpedia is live and reviewable.

What runs today: a Chrome MV3 extension that captures a page or a selection, a
FastAPI/spaCy service that extracts multi-word terms in English and Romanian, a Core
API with password authentication and per-user named-graph isolation, a separate
read-only recommendation microservice that ranks concepts from semantic structure,
declared interests and recorded behaviour and explains every score it gives, and a
React dashboard for searching, editing, linking and discovering vocabulary.

A collection can be published by its owner, after
which every concept in it is dereferenceable at `/id/concept/{id}` to anyone, with no
sign-in, as HTML+RDFa, Turtle, JSON-LD, RDF/XML or N-Triples from the same identifier. The
collection's own address serves the whole vocabulary in the same formats. Withdrawing
publication stops the URL resolving and touches no data. What a published page
discloses is constrained three times over — scope, a CONSTRUCT allow-list, and a record
type with no field for an owner, an interaction or a preference.

SKOS reasoning is materialized per collection graph, never dataset-wide, so inference
cannot become a disclosure channel between accounts, and stale inferences are refreshed
automatically. An interactive knowledge-graph view draws derived edges differently from
asserted ones. The dashboard and the extension are available in **English and Romanian**,
and search ignores diacritics. Rate limiting, backup and restore scripts, and a
production configuration with automatic HTTPS are also included.

**Not done yet:** the deployment itself, the wiki, the technical report, the final user guide and
the video. The extension has not yet been validated as an installed extension in Chrome.

**360 automated tests passed** in the last recorded run, along with the integration
and security checks described in [`docs/testing.md`](docs/testing.md). Extraction quality is measured against a
small hand-annotated evaluation set; `tests/fixtures/evaluation/ANNOTATION-GUIDE.md` says
what that measurement is and is not worth.

See [`docs/requirements.md`](docs/requirements.md) for the status of each requirement.

## Running it

Requires Docker and Docker Compose.

```bash
cp .env.example .env
```

Then set a signing key in `.env`. **The API refuses to start without one** — a default
key committed to a repository would let anyone who has read it mint a token for any
account, which is worse than having no authentication, because it looks like security.

```bash
openssl rand -base64 48       # paste as VOX_AUTH_SIGNING_KEY in .env
docker compose up -d          # also loads the ontology, the public taxonomy and demo data
```

The dashboard and the extension are separate:

```bash
cd apps/web && npm install && npm run dev     # http://127.0.0.1:5173
bash scripts/build-extension.sh               # then Load unpacked from dist/extension
```

Guides: [`docs/user-guide/dashboard.md`](docs/user-guide/dashboard.md) and
[`docs/user-guide/extension-installation.md`](docs/user-guide/extension-installation.md).

To run VoX on a server, with HTTPS and the dashboard included, follow
[`docs/deployment.md`](docs/deployment.md). It needs only Docker, Git and a domain.

Then:

```bash
curl http://127.0.0.1:8081/health
curl http://127.0.0.1:8082/health
curl http://127.0.0.1:8082/api/v1/recommendations/method
```

Everything else needs an account. Register one, then create a collection with one
concept and read it back:

```bash
API=http://127.0.0.1:8081/api/v1
TOKEN=$(curl -s -X POST "$API/auth/register" -H 'Content-Type: application/json' \
  -d "{\"identifier\":\"demo-$RANDOM\",\"password\":\"$(openssl rand -base64 18)\"}" \
  | sed 's/.*"accessToken":"\([^"]*\)".*/\1/')
AUTH="Authorization: Bearer $TOKEN"

ID=$(curl -s -X POST "$API/collections" -H "$AUTH" -H 'Content-Type: application/json' \
  -d '{"titleEn":"Web knowledge"}' | sed 's/.*"id":"\([^"]*\)".*/\1/')
curl -X POST "$API/collections/$ID/concepts" -H "$AUTH" -H 'Content-Type: application/json' \
  -d '{"prefLabels":[{"value":"Semantic Web","language":"en"},{"value":"Web semantic","language":"ro"}]}'

curl -H "$AUTH" "$API/collections/$ID/terms?lang=ro"
curl -H "$AUTH" "$API/candidates?term=knowledge%20graph&lang=en"
curl -H "$AUTH" "$API/collections/$ID/export?format=turtle"
```

The last of those returns the collection as Turtle; `format=jsonld`, `ntriples` and
`rdfxml` also work.

### Tests

```bash
# Everything that needs running services, on a separate stack that is removed afterwards.
# Needs Docker and Python 3, and leaves the development data untouched.
bash scripts/run-tests.sh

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
  queries/       34 versioned SPARQL queries, each with its expected result
  rules/         four SKOS/RDFS inference rules as SPARQL CONSTRUCTs, each citing its authority
  seed/          demo collection and the shared public taxonomy, with verified QIDs
services/
  core-api/            ASP.NET Core 10 + dotNetRDF. The only writer to the graph
  nlp/                 FastAPI + spaCy. Receives text, returns terms; never sees the store
  recommendation-api/  ASP.NET Core 10. Ranks and explains; has no way to write
apps/
  extension/     Chrome MV3: captures the active page or the current selection
  web/           React + TypeScript dashboard: search, edit, link, review, discover
infra/
  fuseki/        Apache Jena Fuseki 6.1.0 on TDB2, built from the official distribution
  caddy/         HTTPS and the reverse proxy of a deployment
contracts/       OpenAPI 3.1 descriptions of what is actually implemented --
                 one per independently deployable service
tests/
  fixtures/evaluation/   hand-annotated gold set for extraction quality
  integration/           query checks, the extraction evaluation harness, and the
                         recommendation end-to-end script
docs/            requirements, testing, architecture, deployment, user guides
```

## Design commitments

- **RDF is the source of truth**, not an export format. Data survives container
  destruction, and CI checks it.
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

Individual contributions will be recorded in the project wiki, written by the members
themselves.
