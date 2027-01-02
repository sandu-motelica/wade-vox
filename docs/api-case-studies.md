# API case studies

Three ways to use the VoX APIs from another program. Every request and response below was recorded on 2 January 2027 on a test installation. Identifiers are shortened and parts of the long answers are left out, marked with `…`.

The full description of all operations is in the OpenAPI contracts: [Core API](../contracts/openapi.yaml) and [Recommendation API](../contracts/openapi-recommendation.yaml).

| | Core API | Recommendation API |
|---|---|---|
| Deployed server | `https://vox-wade.duckdns.org/api/v1` | `https://vox-wade.duckdns.org/rec/api/v1` |
| Development | `http://127.0.0.1:8081/api/v1` | `http://127.0.0.1:8082/api/v1` |

The requests below use the paths of the deployed server. In development, the Recommendation API has no `/rec` prefix.

Identifiers in the test installation start with `https://example.org/vox/`. On the deployed server they start with `https://vox-wade.duckdns.org/`.

## Before you start: get a token

```http
POST /api/v1/auth/register
Content-Type: application/json

{ "identifier": "case-6e073e", "password": "a-long-demo-password" }
```

The answer contains `accessToken`, valid for 12 hours. Send it with every request that needs an account:

```http
Authorization: Bearer <accessToken>
```

For an existing account, use `POST /api/v1/auth/login` with the same body. The identifier is a pseudonym and cannot be an email address.

## Case 1: a reading tool that builds a glossary

A reading application wants to offer its users a glossary. It sends the page to VoX, lets the user choose the terms, and links one of them to Wikidata.

### 1. Create a collection

```http
POST /api/v1/collections

{ "titleEn": "Programming", "titleRo": "Programare" }
```

```json
201 Created
{
  "id": "collection-86c7…",
  "uri": "https://example.org/vox/id/collection-86c7…",
  "titles": { "en": "Programming", "ro": "Programare" },
  "conceptCount": 0, …
}
```

### 2. Extract the terms of a page

```http
POST /api/v1/extract

{
  "url": "https://example.org/articles/java-platform",
  "title": "The Java platform",
  "html": "<html lang=\"en\">…<h1>The Java platform</h1><p>Java is a programming language. The compiler translates Java source code to bytecode, and a virtual machine executes the bytecode.</p>…</html>"
}
```

```json
200 OK
{
  "language": "en",
  "languageDetection": {
    "confident": true,
    "reason": "0 Romanian signal(s) vs 13 English over 40 words", …
  },
  "terms": [
    { "label": "Java platform", "score": 0.793, … },
    {
      "label": "virtual machine",
      "normalized": "virtual machine",
      "language": "en",
      "score": 0.6433,
      "scoreParts": { "frequency": 1, "position": 0.667, "structure": 0,
                      "specificity": 1, "distribution": 0.667, "entity": 0 },
      "explanation": "appears 2×; a 2-word phrase",
      "surfaceForms": [ "virtual machine" ],
      "contexts": [
        { "surfaceForm": "virtual machine",
          "context": "A virtual machine makes bytecode portable.",
          "blockKind": "Paragraph" }, …
      ], …
    },
    { "label": "Java", "score": 0.5203, … }, …
  ], …
}
```

Nothing is stored yet. The application shows the terms with their explanation and the user chooses.

### 3. Save the chosen terms

Send back the chosen terms exactly as they were received:

```http
POST /api/v1/collections/collection-86c7…/terms

{
  "url": "https://example.org/articles/java-platform",
  "title": "The Java platform",
  "language": "en",
  "terms": [ { "label": "virtual machine", … }, { "label": "Java", … }, … ]
}
```

```json
201 Created
{
  "pageUri": "https://example.org/vox/id/page-c256…",
  "concepts": [
    { "uri": "https://example.org/vox/id/concept-789f…", "label": "virtual machine", "language": "en" },
    { "uri": "https://example.org/vox/id/concept-e4ba…", "label": "Java", "language": "en" }, …
  ],
  "triplesWritten": 97
}
```

Saving the same page again updates the terms and creates no duplicates.

### 4. Find out which Java it is

```http
GET /api/v1/collections/collection-86c7…/concepts/concept-e4ba…/candidates?lang=en&limit=4
```

```json
200 OK
{
  "term": "Java",
  "weights": { "sourceScore": 0.5, "contextOverlap": 0.3, "sourceAgreement": 0.12, "descriptionPresent": 0.08 },
  "sources": [
    { "name": "Wikidata", "available": true, … },
    { "name": "DBpedia", "available": true, … }
  ],
  "candidates": [
    { "uri": "http://www.wikidata.org/entity/Q251",
      "description": "object-oriented programming language", "score": 0.72,
      "scoreParts": { "sourceScore": 0.8, "contextOverlap": 0.4, "sourceAgreement": 1, "descriptionPresent": 1 }, … },
    { "uri": "http://www.wikidata.org/entity/Q1025834",
      "description": "town in Java Municipality, Shida Kartli, Georgia", "score": 0.7, … },
    { "uri": "http://dbpedia.org/resource/Java", "score": 0.7, … },
    { "uri": "http://www.wikidata.org/entity/Q61612399",
      "description": "genus of insects", "score": 0.6, … }
  ]
}
```

The other saved terms ("compiler", "bytecode") put the programming language first. Check `sources[].available`: if it is `false`, the source did not answer, which is not the same as "no results".

### 5. Confirm the link

```http
POST /api/v1/collections/collection-86c7…/concepts/concept-e4ba…/mappings

{
  "status": "confirmed",
  "targetUri": "http://www.wikidata.org/entity/Q251",
  "score": 0.72,
  "labels": [ { "value": "Java", "language": "en" } ]
}
```

```json
200 OK
{
  "uri": "https://example.org/vox/id/mapping-5446…",
  "targetUri": "http://www.wikidata.org/entity/Q251",
  "status": "Confirmed", "source": "Wikidata", "score": 0.72, …
}
```

Use `"status": "rejected"` if the candidate is wrong, or `"manual"` for an entity that VoX did not suggest. A second link in the same source is refused:

```json
409 Conflict
{
  "title": "Source already linked",
  "detail": "The concept is linked to another entity of this source. Remove that link first.",
  "code": "source_already_linked", …
}
```

## Case 2: a course website that uses a published vocabulary

A teacher publishes a collection. The website of the course reads it as Linked Data, without an account.

### 1. Publish

Before this step, the address of a concept answers 404, the same as an address that does not exist.

```http
PUT /api/v1/collections/collection-86c7…/visibility

{ "visibility": "public" }
```

```json
200 OK
{
  "isPublic": true,
  "publishedAt": "2027-01-02T16:50:01.2970263+00:00",
  "publicUrl": "https://example.org/vox/id/collection-86c7…", …
}
```

### 2. Read a concept in the format you need

There is one address for each concept. The `Accept` header chooses the format:

| `Accept` | `?format=` | Answer |
|---|---|---|
| `text/html` | | Page with RDFa (Schema.org and SKOS) |
| `text/turtle` | `turtle` | Turtle |
| `application/ld+json` | `jsonld` | JSON-LD |
| `application/rdf+xml` | `rdfxml` | RDF/XML |
| `application/n-triples` | `ntriples` | N-Triples |

```http
GET /id/concept-e4ba…
Accept: text/turtle
```

```turtle
id:collection-86c7… a skos:ConceptScheme ;
    dcterms:title "Programming"@en , "Programare"@ro .

id:concept-e4ba… a skos:Concept ;
    skos:prefLabel  "Java"@en ;
    skos:exactMatch wd:Q251 ;
    skos:inScheme   id:collection-86c7… .
```

The website can follow `skos:exactMatch` to Wikidata for more information. The address of the collection works in the same way and returns all its concepts:

```bash
curl -H 'Accept: application/ld+json' https://vox-wade.duckdns.org/id/collection-…
```

The answers contain no information about the owner or the pages that were read.

## Case 3: a learning application that suggests what to study next

The application uses the Recommendation API. The token is the same as for the Core API.

### 1. Ask for recommendations

```http
GET /rec/api/v1/recommendations?lang=en&limit=2
```

```json
200 OK
{
  "coldStart": false,
  "strategy": "hybrid over content + behaviour",
  "weights": { "content": 0.714…, "profile": 0, "behaviour": 0.285… },
  "recommendations": [
    {
      "conceptUri": "https://cso.kmi.open.ac.uk/topics/ada_programming_language",
      "label": "Ada",
      "definition": "programming language",
      "topic": "Computer programming",
      "score": 0.4981,
      "signals": [
        { "name": "content", "value": 0.5641, "weight": 0.714…, "contribution": 0.402…,
          "explanation": "Shares 1 semantic feature(s) with concepts you have engaged with.", … },
        { "name": "profile", "value": 0, "weight": 0, … },
        { "name": "behaviour", "value": 0.3333, "weight": 0.285…, "contribution": 0.095…, … }
      ], …
    }, …
  ]
}
```

This user has not declared any interest, so the weight of the profile is shared between the other two signals. Each signal also has `reasons` with stable codes, which a client can translate.

### 2. Declare an interest

`GET /api/v1/topics?lang=en` returns the topics with their addresses.

```http
PUT /api/v1/profile/preferences

{
  "languages": [ "en" ],
  "topics": [ { "topic": "https://example.org/vox/id/topic-artificial-intelligence", "weight": 0.8 } ]
}
```

### 3. Ask again

Now all three signals count:

```json
{
  "strategy": "hybrid over content + profile + behaviour",
  "weights": { "content": 0.5, "profile": 0.3, "behaviour": 0.2 },
  "candidatesConsidered": 185,
  "recommendations": [
    { "label": "Ada", "score": 0.3953, … }
  ], …
}
```

"Ada" is still first, because the saved terms are about programming. Its score is lower, because it is outside the declared topic. The number of concepts considered grew from 91 to 185, since the new topic was added.

`GET /rec/api/v1/recommendations/method` returns the weights and the source of the algorithm.

## Errors

| Status | When | Example |
|---|---|---|
| 400 | The request is malformed | A label in French: `Language must be 'en' or 'ro'.` |
| 401 | The token is missing or expired | |
| 404 | The resource does not exist or is not yours | `collection_not_found` |
| 409 | The request conflicts with the stored data | `source_already_linked` |
| 422 | The data breaks the model (SHACL) | |
| 429 | Too many requests | Wait and try again |
| 503 | A service is not available | |

```json
404 Not Found
{
  "title": "Collection not found",
  "detail": "No collection 'collection-00' is visible to you.",
  "errors": [],
  "code": "collection_not_found"
}
```

Use `code` in programs, because the text can change.
