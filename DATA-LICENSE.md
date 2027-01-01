# Data licensing — VoX

This file covers **data**, not source code. Source code is licensed under the MIT
License (see `LICENSE`).

## 1. Data originated by this project

The VoX vocabulary (`semantic/ontology/vox.ttl`), the SHACL shapes
(`semantic/shapes/`), the SPARQL query library (`semantic/queries/`) and the
project's own seed/demo data (`semantic/seed/`) are released under
**Creative Commons Attribution 4.0 International (CC BY 4.0)**. The public taxonomy
(`semantic/seed/public-taxonomy.ttl`) is derived from third-party data; see section 2.

- Licence text: https://creativecommons.org/licenses/by/4.0/
- Attribution: "VoX — Web Vocabulary Extractor, Motelica Sandu & Avram Tudor-Nicolae,
  FII UAIC, WADe 2026–2027".

## 2. Third-party data referenced or retrieved at runtime

VoX links to and retrieves small amounts of data from external knowledge bases. That
data remains under its own licence and is **not** relicensed by this project.

| Source | Data used | Licence |
|---|---|---|
| Wikidata | Entity identifiers (QIDs), labels, aliases, descriptions, types | CC0 1.0 Universal (public domain dedication) |
| Computer Science Ontology (CSO) 3.5, https://cso.kmi.open.ac.uk | Topic names and hierarchy of the public taxonomy, reduced to the concepts that Wikidata names in English and Romanian | CC BY 4.0 |
| DBpedia | Resource URIs, labels, abstracts, rdf:type statements | CC BY-SA 3.0 (text derived from Wikipedia); DBpedia ontology CC BY-SA 3.0 |
| Schema.org | Type and property vocabulary terms | CC BY-SA 3.0 |
| SKOS, RDF/RDFS, PROV-O, DCAT | Vocabulary terms | W3C Document Licence / W3C Software and Document Licence |
| Dublin Core Terms | Vocabulary terms | CC BY 4.0 (DCMI) |

CSO is described in: Salatino, A. A., Thanapalasingam, T., Mannocci, A., Osborne, F. and
Motta, E. "The Computer Science Ontology: A Large-Scale Taxonomy of Research Areas",
International Semantic Web Conference, 2018.

Consequence of CC BY-SA on DBpedia abstracts: VoX stores DBpedia abstracts only as
short, attributed quotations tied to their source URI, and always renders the source
URI next to them. VoX does not relicense them and does not redistribute them as
project-originated content.

## 3. Captured web pages

VoX stores, for a page the user explicitly captures: the URL, the title, the detected
language, the capture timestamp, and **short context snippets** around extracted
terms. VoX does **not** store or republish the full text of third-party pages. Users
remain responsible for the pages they choose to capture.

## 4. Test fixtures

HTML fixtures under `tests/fixtures/` are either authored by this project (CC BY 4.0)
or derived from documents whose licence permits such use; each fixture records its
origin and licence in a comment header.
