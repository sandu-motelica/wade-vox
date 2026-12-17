# C4 level 1 — System context

VoX turns web pages a user is reading into a personal, multilingual vocabulary whose
terms are linked to entities in public knowledge bases.

```mermaid
C4Context
  title VoX — System context

  Person(student, "Student or researcher", "Reads technical documentation and articles in English and Romanian")

  System(vox, "VoX", "Extracts a multilingual vocabulary from HTML and links each term to a knowledge model")

  System_Ext(wikidata, "Wikidata", "Public knowledge base. Entity search and SPARQL. Data CC0")
  System_Ext(dbpedia, "DBpedia", "Public knowledge base extracted from Wikipedia. SPARQL. Data CC BY-SA")
  System_Ext(schemaorg, "Schema.org", "Type vocabulary used to describe resources and to annotate public pages")
  System_Ext(browser, "Chromium browser", "Hosts the VoX extension and renders the dashboard")

  Rel(student, browser, "Reads pages, captures terms, reviews mappings")
  Rel(browser, vox, "HTTPS / REST")
  Rel(vox, wikidata, "Entity search and SPARQL", "HTTPS")
  Rel(vox, dbpedia, "SPARQL", "HTTPS")
  Rel(vox, schemaorg, "Reuses vocabulary terms")
  Rel(vox, browser, "HTML+RDFa, Turtle, JSON-LD for shared resources")
```

## Boundaries

What VoX does: capture explicitly, extract terms, propose candidate entities, let the
user confirm or reject, store the result as RDF, answer questions about it with
SPARQL, recommend related concepts, and publish a chosen collection as Linked Data.

What VoX does not do: crawl the web, fetch arbitrary URLs server-side, translate text,
or assert an identity between a term and an external entity without the user's
confirmation.

## Trust

The captured HTML is untrusted input. It is parsed inert, never executed, size-capped,
and only short quotations are retained. The external knowledge bases are untrusted for
availability — every call has a timeout, a retry budget and a cache, and an outage is
reported to the user rather than disguised as an empty result.

Personal data is kept out of the RDF domain graph by construction: users are
pseudonymous identifiers, and the SHACL `PersonShape` refuses `schema:email` and
`schema:telephone` outright.
