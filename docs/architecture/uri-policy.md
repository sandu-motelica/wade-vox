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

It used to apply to a user as well, and that was a defect. Until P4 the pseudonymous
identifier mapped deterministically to one owner resource, which meant every
collection ever stored under the name `alice` resolved to the owner IRI that
registering "alice" produced: the first person to claim a name inherited whatever had
been stored under it, and a freed name carried its contents to its next holder.
Ownership is now a **minted** IRI, generated at registration and unpredictable from
the name. Only the `vox:Account` resource, which is what a login looks up, is still
derived from the identifier -- it has to be, because the identifier is the key the
lookup has. The account points at the owner; nothing computes the owner from a name.
See `ProfileAndOwnershipTests`.

## Content negotiation (P5, implemented)

`GET /id/concept/{id}` serves HTML+RDFa, Turtle, JSON-LD or RDF/XML from one
identifier, chosen by the `Accept` header and overridable with `?format=`.

A bare `Accept: */*` -- what curl sends -- is answered with Turtle, not HTML. A client
that expresses no preference at a resource IRI is far more likely to be a data client
than a browser, and the alternative is that every script has to opt out of a web page
it cannot use.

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

No label, no personal data, no secret, no internal hostname. The last one was a real
defect found in P1: dotNetRDF set an exported graph's base to the Fuseki endpoint it
had queried, which would have published `http://127.0.0.1:3030/vox/query` inside every
exported file. `FusekiRdfStore.ConstructAsync` now sets the base to the configured
public namespace.
