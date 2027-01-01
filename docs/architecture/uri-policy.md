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

Users are different. The owner of a collection has a **random** IRI, generated at
registration. If it were derived from the account name, anyone who registered a
previously used name would inherit its collections. Only the `vox:Account` resource is
derived from the identifier, because sign-in must find it by that identifier. The
account then points to the owner. `ProfileAndOwnershipTests` checks this.

## Content negotiation

`GET /id/{localName}` serves any published concept or collection as HTML+RDFa, Turtle,
JSON-LD, RDF/XML or N-Triples from one identifier, chosen by the `Accept` header and
overridable with `?format=`. For a collection, the RDF holds the whole vocabulary, while
the HTML page lists its concepts.

A bare `Accept: */*` -- what curl sends -- is answered with Turtle, not HTML. A client
that expresses no preference at a resource IRI is far more likely to be a data client
than a browser, and the alternative is that every script has to opt out of a web page
it cannot use.

The links on an HTML page lead to `/id/{localName}` on the server that rendered it, while
the RDFa keeps the full identifier. The pages can therefore be browsed in a local run,
where `VOX_BASE_URI` is not the address in use. A deployment must serve `/id/` at the root
of its origin.

The identifier is the same in every representation, and it does not carry the API
version: `/id/` sits outside `/api/v1/` precisely because a versioned identifier stops
resolving when the version changes, which is the one thing a persistent URI must not
do.

Dereferencing is also the point at which publication is enforced. The URI exists from
the moment the concept does, but it resolves only while its collection is published;
before that, and for an identifier that was never minted, the answer is the same 404.
Distinguishing the two would let anyone enumerate private collections by probing
identifiers and reading status codes.

## What must never appear in a URI

No label, no personal data, no secret and no internal hostname. dotNetRDF sets the base
of an exported graph to the endpoint it queried, which would publish the internal Fuseki
address in every exported file. `FusekiRdfStore.ConstructAsync` therefore sets the base
to the configured public namespace.
