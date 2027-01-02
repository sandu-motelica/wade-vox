# VoX: Web Vocabulary Extractor

VoX is our project for the Web Application Development (WADe) course at the Faculty of Computer Science, Alexandru Ioan Cuza University of Iași (2026-2027).

While you read a web page in English or Romanian, VoX picks out the important terms, helps you link them to Wikidata and DBpedia, and saves them as RDF. You can then search your vocabulary, publish it as Linked Data and get suggestions of related concepts.

**Online:** <https://vox-wade.duckdns.org>

VoX is deployed on AWS, with HTTPS. Open the link, create an account and start your vocabulary.

## What you can do

- Extract terms from a whole page or from a selected part, with our Chrome extension.
- Keep the terms you choose in your own collections.
- Link a term to an entity from Wikidata or DBpedia. VoX explains each suggestion, and a link counts only after you confirm it.
- Add relations between terms, or accept the ones suggested from our taxonomy and from Wikidata.
- Search, edit and delete terms, and export a collection as Turtle, JSON-LD, RDF/XML or N-Triples.
- Publish a collection. Each concept then has a public address, which returns an HTML page with RDFa or the RDF data.
- Get recommended concepts based on your interests and saved terms, each with the reason for it.
- Use the interface in English or Romanian.

## How it is built

VoX is made of a few services, each in its own Docker container.

| Part | What it does | Made with | Folder |
|---|---|---|---|
| Browser extension | Reads the page when you ask | Chrome Manifest V3, plain JavaScript | `apps/extension` |
| Dashboard | Where you manage your vocabulary | React, TypeScript, Vite | `apps/web` |
| Core API | Main REST API, the only service that writes data | ASP.NET Core 10, dotNetRDF, AngleSharp | `services/core-api` |
| NLP service | Finds terms in text | Python 3.12, FastAPI, spaCy | `services/nlp` |
| Recommendation API | Suggests concepts, only reads data | ASP.NET Core 10 | `services/recommendation-api` |
| Triple store | Keeps the data | Apache Jena Fuseki 6.1.0 (TDB2) | `infra/fuseki` |
| Reverse proxy | HTTPS on the server | Caddy | `infra/caddy` |

The folder `semantic/` holds the Semantic Web part: our ontology, the SHACL shapes, the SPARQL queries, the inference rules and the initial data. The REST APIs are described with OpenAPI 3.1 in `contracts/`.

## Main decisions

- **RDF is our only database.** We have no SQL database.
- **We reuse known vocabularies:** SKOS, Schema.org, Dublin Core and PROV-O. We add a `vox:` term only when none of them fits.
- **Features are built on SPARQL.** The 34 queries are separate files in `semantic/queries/`.
- **Simple reasoning.** Four rules in `semantic/rules/` add facts that follow from the data, for example the inverse of a broader relation. Derived facts are kept apart from the ones you entered.
- **Data is checked with SHACL** before it is saved.
- **Each collection has its own named graph**, so one user cannot read another user's data.

## Run it on your computer

You need Docker with Docker Compose, and Node.js 22 for the dashboard. On Windows, run the commands in Git Bash.

1. Create the configuration file and a signing key:

   ```bash
   cp .env.example .env
   openssl rand -base64 48
   ```

   Put the generated key in `.env` as `VOX_AUTH_SIGNING_KEY`. The API does not start without it.

2. Start the services. This also loads the ontology, the public taxonomy and a demo collection:

   ```bash
   docker compose up -d
   curl http://127.0.0.1:8081/health
   curl http://127.0.0.1:8082/health
   ```

3. Build the extension, then open `chrome://extensions`, turn on **Developer mode** and load `dist/extension` with **Load unpacked**:

   ```bash
   bash scripts/build-extension.sh
   ```

4. Start the dashboard and open <http://127.0.0.1:5173>:

   ```bash
   cd apps/web
   npm install
   npm run dev
   ```

More details are in the guides for the [dashboard](docs/user-guide/dashboard.md) and the [extension](docs/user-guide/extension-installation.md).

## Try the API

This example creates an account and a collection with one concept, then downloads the collection as Turtle:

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

curl -H "$AUTH" "$API/collections/$ID/export?format=turtle"
```

All the routes are in [`contracts/`](contracts/), and longer examples are in the [API case studies](docs/api-case-studies.md).

## Run it on a server

The [deployment guide](docs/deployment.md) shows how we put VoX on AWS. The server needs Git, Docker and a domain name. You set three values in `.env` and run `docker compose up -d --build`, and Caddy gets the HTTPS certificate by itself.

## Tests

Latest results, from 2 January 2027:

| Tests | Result |
|---|---|
| Core API | 269 passed |
| Recommendation API | 36 passed |
| NLP service | 57 passed |
| User journeys over HTTP | 95 checks passed |
| Security probes | 90 passed |
| Linked Data checks | 78 passed |

To run the .NET tests and the checks that need running services:

```bash
bash scripts/run-tests.sh
```

It needs Docker and Python 3. It uses a separate set of containers, so your own data is not touched. GitHub Actions also runs the tests on every push to `main`. The other results, including performance and extraction quality, are in [testing](docs/testing.md).

## What is still missing

- The video, and the publication of the project wiki.
- The full [manual test](docs/extension-manual-test.md) of the extension.
- Term explanations are only in English.
- Collections cannot be renamed.
- The extension is not in the Chrome Web Store.

The status of every requirement is in [requirements](docs/requirements.md).

## Documentation

- [Requirements and their status](docs/requirements.md)
- [Testing](docs/testing.md)
- [Deployment](docs/deployment.md)
- [Technical report](https://sandu-motelica.github.io/wade-vox/technical-report/)
- [User guide](https://sandu-motelica.github.io/wade-vox/user-guide/), with three case studies
- [API case studies](docs/api-case-studies.md)
- Detailed guides: [dashboard](docs/user-guide/dashboard.md), [extension](docs/user-guide/extension-installation.md), [recommendations](docs/user-guide/recommendations.md)
- Architecture: [context](docs/architecture/c4-context.md), [containers](docs/architecture/c4-container.md), [components](docs/architecture/c4-component.md), [sequence diagrams](docs/architecture/sequence-diagrams.md), [URI policy](docs/architecture/uri-policy.md), [extraction flow](docs/architecture/extraction-flow.md), [recommendation method](docs/architecture/recommendation-method.md), [design decisions](docs/architecture/design-decisions.md)

## License

The code is under the MIT license (`LICENSE`). Our data (ontology, shapes, queries and initial data) is under CC BY 4.0 (`DATA-LICENSE.md`). The public taxonomy is based on the [Computer Science Ontology](https://cso.kmi.open.ac.uk) (CC BY 4.0). Wikidata data is CC0 and DBpedia data is CC BY-SA. See `THIRD-PARTY-NOTICES.md` for the full list.

## Team

- **Motelica Sandu**, MISS22
- **Avram Tudor-Nicolae**, MISS21

Each of us will describe their own contribution in the project wiki.
