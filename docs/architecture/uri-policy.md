# URI policy

Every resource VoX creates gets a stable HTTPS identifier. This is what makes the data
Linked Data rather than a private database that happens to use RDF.

## Shape

```
{VOX_BASE_URI}vocab#{Term}      vocabulary terms   https://example.org/vox/vocab#TermOccurrence
{VOX_BASE_URI}id/{localName}    instances          https://example.org/vox/id/concept-9f2c...
{VOX_BASE_URI}graph/...         named graphs       https://example.org/vox/graph/collection/web-knowledge
```

`VOX_BASE_URI` is configuration, fixed once per deployment. The development default is
`https://example.org/vox/`, because `example.org` is IANA-reserved for documentation —
it is a placeholder that is honest about being one, rather than a domain we do not own.

## Local names are opaque

A local name is a type prefix plus a random 128-bit value: `concept-9f2c…`. It never
encodes a label.

This is deliberate. If an identifier contained the label, renaming a concept would
either change its identity — breaking every reference and every export already
published — or leave a misleading identifier behind. Opaque identifiers mean a label
is data, and data can be corrected.

## Deterministic identifiers where identity comes from the input

One exception: a captured page is identified by a hash of its URL
(`VoxUri.Deterministic`). Capturing the same page twice must not create two page
resources, because then occurrences of the same term on the same page would appear
unrelated. The natural key is the URL, so the identifier is derived from it:
SHA-256 truncated to 128 bits, which is opaque in exactly the same way.

The same applies to a user: the pseudonymous identifier maps deterministically to one
`schema:Person` resource.

## Content negotiation (P5)

`GET /id/{type}/{id}` will serve HTML+RDFa by default and Turtle, JSON-LD or RDF/XML
according to the `Accept` header, with the same identifier in every representation.
The export endpoint already serves four serializations from the same CONSTRUCT.

## What must never appear in a URI

No label, no personal data, no secret, no internal hostname. The last one was a real
defect found in P1: dotNetRDF set an exported graph's base to the Fuseki endpoint it
had queried, which would have published `http://127.0.0.1:3030/vox/query` inside every
exported file. `FusekiRdfStore.ConstructAsync` now sets the base to the configured
public namespace.
