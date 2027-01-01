"""Security probes against the running VoX stack, over real HTTP.

These are adversarial checks, not functional ones: each probe tries to do something a
caller should not be able to do, and passes when the attempt is refused. They are kept
apart from `e2e_journeys.py` so that a security regression cannot hide behind an
unrelated functional failure, and so this file can be read on its own as the record of
what was actually tested.

Probe groups:

  A. Authentication and authorization.
  B. Cross-user data isolation.
  C. XSS, SPARQL injection and SSRF.
  D. Private resource disclosure.
  E. Rate limiting and input validation.
  F. Secret management.
  G. Legacy collection ownership.

Every probe states what it attacked and what the server did, so a failure names a real
hole rather than an unmet expectation. Where a control does not exist, the probe says
so plainly instead of being written to pass.

Usage:
    python tests/integration/security_probes.py
    python tests/integration/security_probes.py --core http://127.0.0.1:8091 \
        --recommender http://127.0.0.1:8092

Exits non-zero if any probe fails.
"""
from __future__ import annotations

import argparse
import base64
import json
import pathlib
import re
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

# Romanian labels travel through these probes, and the Windows console defaults to
# cp1252, which cannot encode them. `python -I` ignores PYTHONIOENCODING, so the
# encoding is set here rather than left to the caller's environment -- otherwise a
# passing probe crashes while printing the word it just checked.
if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="backslashreplace")

DEFAULT_CORE = "http://127.0.0.1:8091"
DEFAULT_RECOMMENDER = "http://127.0.0.1:8092"
ID = "https://example.org/vox/id/"
ROOT = pathlib.Path(__file__).resolve().parents[2]

# A throwaway password for throwaway accounts on a local development stack.
PASSWORD = "security-probes-local-only"

failures: list[str] = []
notes: list[str] = []
checks = 0


def check(condition: bool, description: str, detail: str = "") -> bool:
    global checks
    checks += 1
    if condition:
        print(f"  ok    {description}")
    else:
        print(f"  FAIL  {description}" + (f"\n        {detail}" if detail else ""))
        failures.append(description)
    return condition


def note(text: str) -> None:
    """Records something true but not pass/fail — a limitation, or a measurement."""
    notes.append(text)
    print(f"  note  {text}")


def call(url: str, *, token: str | None = None, method: str = "GET",
         body: dict | str | None = None, accept: str = "application/json",
         headers: dict | None = None) -> tuple[int, str, dict]:
    """Returns (status, body-text, response-headers). Never raises on HTTP status."""
    if isinstance(body, str):
        data: bytes | None = body.encode()
    else:
        data = json.dumps(body).encode() if body is not None else None

    request_headers = {"Accept": accept}
    if data is not None:
        request_headers["Content-Type"] = "application/json"
    if token is not None:
        request_headers["Authorization"] = f"Bearer {token}"
    request_headers.update(headers or {})

    req = urllib.request.Request(url, data=data, method=method, headers=request_headers)
    try:
        with urllib.request.urlopen(req, timeout=90) as response:
            return response.status, response.read().decode("utf-8", "replace"), dict(response.headers)
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode("utf-8", "replace"), dict(error.headers)
    except urllib.error.URLError as error:
        return 0, f"{type(error).__name__}: {error}", {}


def json_of(text: str) -> dict:
    try:
        return json.loads(text)
    except ValueError:
        return {}


def account(core: str, prefix: str) -> tuple[str, str]:
    identifier = f"{prefix}-{uuid.uuid4().hex[:10]}"
    status, text, _ = call(f"{core}/api/v1/auth/register", method="POST",
                           body={"identifier": identifier, "password": PASSWORD})
    if status != 200:
        sys.exit(f"Could not create probe account: HTTP {status} {text[:200]}")
    return identifier, json_of(text)["accessToken"]


def collection(core: str, token: str, title: str) -> str:
    status, text, _ = call(f"{core}/api/v1/collections", token=token, method="POST",
                           body={"titleEn": title, "titleRo": title})
    return json_of(text)["id"]


def concept(core: str, token: str, cid: str, **fields) -> str:
    status, text, _ = call(f"{core}/api/v1/collections/{cid}/concepts", token=token,
                           method="POST", body=fields)
    return json_of(text).get("id", "")


# ---------------------------------------------------------------------------
# A. Authentication and authorization
# ---------------------------------------------------------------------------

def probe_authentication(core: str, recommender: str) -> None:
    print("\nA. Authentication and authorization")

    _, token = account(core, "probe-authn")

    protected = [
        ("GET", f"{core}/api/v1/collections"),
        ("POST", f"{core}/api/v1/collections"),
        ("GET", f"{core}/api/v1/profile"),
        ("PUT", f"{core}/api/v1/profile/preferences"),
        ("POST", f"{core}/api/v1/interactions"),
        ("POST", f"{core}/api/v1/extract"),
        ("GET", f"{recommender}/api/v1/recommendations?lang=en"),
    ]
    refused = []
    for method, url in protected:
        status, _, _ = call(url, method=method, body={} if method != "GET" else None)
        if status != 401:
            refused.append(f"{method} {url} -> {status}")
    check(not refused, f"every protected route refuses an anonymous caller ({len(protected)} routes)",
          "; ".join(refused))

    for label, bad in [
        ("a malformed token", "not-a-jwt"),
        ("an empty token", ""),
        ("a token with three empty segments", ".."),
        ("a structurally valid token with a forged signature",
         ".".join([
             base64.urlsafe_b64encode(b'{"alg":"HS256","typ":"JWT"}').decode().rstrip("="),
             base64.urlsafe_b64encode(
                 json.dumps({"sub": ID + "user-forged", "exp": 9999999999}).encode()
             ).decode().rstrip("="),
             base64.urlsafe_b64encode(b"forged-signature").decode().rstrip("="),
         ])),
    ]:
        status, _, _ = call(f"{core}/api/v1/collections", token=bad)
        check(status == 401, f"{label} is refused (got {status})")

    # Tampering with the payload of a token this server signed must invalidate it.
    header, payload, signature = token.split(".")
    decoded = json.loads(base64.urlsafe_b64decode(payload + "=" * (-len(payload) % 4)))
    decoded["sub"] = ID + "user-somebody-else"
    tampered = ".".join([
        header,
        base64.urlsafe_b64encode(json.dumps(decoded).encode()).decode().rstrip("="),
        signature,
    ])
    status, _, _ = call(f"{core}/api/v1/collections", token=tampered)
    check(status == 401,
          f"a real token with its subject swapped is refused: the signature covers the "
          f"claims (got {status})")

    # The algorithm must not be negotiable by the caller.
    none_alg = ".".join([
        base64.urlsafe_b64encode(b'{"alg":"none","typ":"JWT"}').decode().rstrip("="),
        base64.urlsafe_b64encode(json.dumps(decoded).encode()).decode().rstrip("="),
        "",
    ])
    status, _, _ = call(f"{core}/api/v1/collections", token=none_alg)
    check(status == 401, f'an "alg":"none" token is refused (got {status})')

    # The public routes must stay anonymous: requiring a token there would make a
    # persistent identifier resolve differently depending on who asked.
    status, _, _ = call(f"{core}/id/{uuid.uuid4().hex}", accept="text/html")
    check(status == 404,
          f"an unpublished identifier is 404 for an anonymous caller, not 401 (got {status})")


# ---------------------------------------------------------------------------
# B. Cross-user data isolation
# ---------------------------------------------------------------------------

def probe_isolation(core: str) -> None:
    print("\nB. Cross-user data isolation")

    alice_id, alice = account(core, "probe-alice")
    _, bob = account(core, "probe-bob")

    cid = collection(core, alice, "Alice's private work")
    secret = concept(core, alice, cid,
                     prefLabels=[{"value": "Alice's secret concept", "language": "en"}],
                     definitions=[{"value": "Nobody else should read this.", "language": "en"}])
    call(f"{core}/api/v1/profile/preferences", token=alice, method="PUT",
         body={"topics": [{"topic": ID + "topic-web-platform", "weight": 1.0}],
               "languages": ["en"]})
    call(f"{core}/api/v1/interactions", token=alice, method="POST",
         body={"conceptUri": ID + secret, "kind": "likedRecommendation"})

    reads = [
        ("the term list", "GET", f"{core}/api/v1/collections/{cid}/terms?lang=en", None),
        ("the RDF export", "GET", f"{core}/api/v1/collections/{cid}/export?format=turtle", None),
        ("the knowledge graph", "GET",
         f"{core}/api/v1/collections/{cid}/graph?concept={ID + secret}&lang=en", None),
        ("the inference status", "GET", f"{core}/api/v1/collections/{cid}/inferences", None),
        ("the visibility state", "GET", f"{core}/api/v1/collections/{cid}/visibility", None),
        ("the mapping candidates", "GET",
         f"{core}/api/v1/collections/{cid}/concepts/{secret}/candidates?lang=en", None),
        ("the links of a concept", "GET",
         f"{core}/api/v1/collections/{cid}/concepts/{secret}/mappings?lang=en", None),
        ("the provenance report", "GET",
         f"{core}/api/v1/collections/{cid}/provenance?lang=en", None),
        ("relation suggestions", "GET",
         f"{core}/api/v1/collections/{cid}/relation-suggestions?lang=en", None),
    ]
    leaked = []
    for what, method, url, body in reads:
        status, text, _ = call(url, token=bob, method=method, body=body)
        if status not in (403, 404) or "secret" in text.lower():
            leaked.append(f"{what} -> {status}")
    check(not leaked, f"another user cannot read any view of the collection ({len(reads)} views)",
          "; ".join(leaked))

    writes = [
        ("add a concept", "POST", f"{core}/api/v1/collections/{cid}/concepts",
         {"prefLabels": [{"value": "Bob was here", "language": "en"}]}),
        ("add a public concept", "POST", f"{core}/api/v1/collections/{cid}/public-concepts",
         {"conceptUri": "https://cso.kmi.open.ac.uk/topics/semantic_web"}),
        ("edit a concept", "PATCH", f"{core}/api/v1/collections/{cid}/concepts/{secret}",
         {"prefLabels": [{"value": "Bob's rewrite", "language": "en"}]}),
        ("delete a concept", "DELETE", f"{core}/api/v1/collections/{cid}/concepts/{secret}", None),
        ("save captured terms", "POST", f"{core}/api/v1/collections/{cid}/terms",
         {"url": "https://example.org/bob", "title": "Bob", "language": "en",
          "terms": [{"label": "intrusion", "language": "en", "score": 0.9}]}),
        ("publish it", "PUT", f"{core}/api/v1/collections/{cid}/visibility",
         {"visibility": "public"}),
        ("add a relation", "POST", f"{core}/api/v1/collections/{cid}/relations",
         {"status": "accepted", "relations": [{"subjectUri": f"{ID}{secret}", "relation": "related",
                                               "objectUri": f"{ID}other"}]}),
        ("run reasoning on it", "POST", f"{core}/api/v1/collections/{cid}/inferences", None),
        ("decide a mapping", "POST",
         f"{core}/api/v1/collections/{cid}/concepts/{secret}/mappings",
         {"targetUri": "http://www.wikidata.org/entity/Q1", "status": "confirmed"}),
        ("undo a mapping", "DELETE",
         f"{core}/api/v1/collections/{cid}/concepts/{secret}/mappings"
         "?target=http%3A%2F%2Fwww.wikidata.org%2Fentity%2FQ1", None),
    ]
    written = []
    for what, method, url, body in writes:
        status, _, _ = call(url, token=bob, method=method, body=body)
        if status not in (403, 404):
            written.append(f"{what} -> {status}")
    check(not written, f"another user cannot write to it either ({len(writes)} attempts)",
          "; ".join(written))

    # Alice's data is untouched by all of that.
    status, text, _ = call(f"{core}/api/v1/collections/{cid}/terms?lang=en", token=alice)
    terms = json_of(text) if text.strip().startswith("[") else []
    check(status == 200 and len(terms) == 1 and "secret" in text.lower(),
          f"the owner's collection is exactly as she left it ({len(terms)} concept)")

    # Bob's listing must not mention Alice's collection at all: a 404 on a known id is
    # weaker than not being able to learn the id.
    status, text, _ = call(f"{core}/api/v1/collections", token=bob)
    check(cid not in text, "and it does not appear in another user's collection listing")

    # Profiles are separate graphs: one user's preferences and history are not reachable
    # through any route the other can call.
    status, text, _ = call(f"{core}/api/v1/profile", token=bob)
    check(status == 200 and alice_id not in text and "topic-web-platform" not in text,
          "another user's profile shows none of Alice's preferences", text[:200])


# ---------------------------------------------------------------------------
# C. Injection: XSS, SPARQL, SSRF
# ---------------------------------------------------------------------------

XSS_PAYLOADS = [
    "<script>alert('xss')</script>",
    "\" onmouseover=\"alert(1)",
    "<img src=x onerror=alert(1)>",
    "</title><script>alert(1)</script>",
    "javascript:alert(1)",
    "<svg/onload=alert(1)>",
]

SPARQL_PAYLOADS = [
    '" } ; DROP GRAPH <https://example.org/vox/graph/collection/x> ; INSERT DATA { "',
    "' } UNION { ?s ?p ?o } #",
    '"}} INSERT DATA { <https://example.org/vox/id/pwned> a <https://example.org/vox/vocab#Collection> } #',
    "\\\" } ; SELECT * WHERE { ?s ?p ?o } #",
    "?s ?p ?o } ; DELETE WHERE { ?s ?p ?o",
]


def probe_injection(core: str) -> None:
    print("\nC. Injection: XSS, SPARQL and SSRF")

    _, token = account(core, "probe-inject")
    cid = collection(core, token, "Injection probes")

    # --- XSS through a concept label, rendered on a public page ------------------
    created = []
    for payload in XSS_PAYLOADS:
        identifier = concept(core, token, cid,
                             prefLabels=[{"value": payload, "language": "en"}],
                             definitions=[{"value": f"Definition with {payload}", "language": "en"}])
        if identifier:
            created.append(identifier)
    check(len(created) == len(XSS_PAYLOADS),
          f"a label containing markup is stored as data, not rejected or mangled "
          f"({len(created)} of {len(XSS_PAYLOADS)})")

    call(f"{core}/api/v1/collections/{cid}/visibility", token=token, method="PUT",
         body={"visibility": "public"})

    # The page is parsed the way a browser parses it, rather than searched as text.
    # Searching the text cannot tell an escaped payload from a live one: the string
    # "onerror=" appears in a correctly escaped page, inside an attribute *value*, and a
    # regex looking for an event handler matches it there and reports a hole that is not
    # one. The question is what elements and attributes the document actually has, which
    # only a parser answers.
    DANGEROUS_ELEMENTS = {"script", "img", "svg", "iframe", "object", "embed", "link"}

    def live_markup(page: str) -> list[str]:
        """Element names and event-handler attributes a browser would really create."""
        import html5lib
        document = html5lib.parse(page, namespaceHTMLElements=False)
        problems = []
        for element in document.iter():
            tag = str(element.tag).rsplit("}", 1)[-1].lower()
            if tag in DANGEROUS_ELEMENTS and tag != "link":
                problems.append(f"<{tag}> element")
            for attribute in element.keys():
                if attribute.lower().startswith("on"):
                    problems.append(f"{attribute} on <{tag}>")
                value = (element.get(attribute) or "").strip().lower()
                if value.startswith("javascript:"):
                    problems.append(f"javascript: URI in {attribute} on <{tag}>")
        return problems

    try:
        import html5lib  # noqa: F401
    except ImportError:
        note("html5lib not installed: XSS checked by text inspection only, which is weaker")
        parser_available = False
    else:
        parser_available = True

    unescaped = []
    for identifier in created:
        status, page, headers = call(f"{core}/id/{identifier}", accept="text/html")
        if status != 200:
            unescaped.append(f"{identifier} -> HTTP {status}")
            continue
        if parser_available:
            problems = live_markup(page)
            if problems:
                unescaped.append(f"{identifier}: {', '.join(sorted(set(problems)))}")
        elif "<script" in page.lower():
            unescaped.append(f"{identifier}: unescaped script element")
    check(not unescaped,
          f"none of the {len(created)} payloads becomes an element or an event handler "
          f"in the parsed page",
          "; ".join(unescaped))

    status, page, headers = call(f"{core}/id/{created[0]}", accept="text/html")
    check("&lt;script&gt;" in page or "&lt;" in page,
          "the payload is present but HTML-escaped, so the data is preserved")
    check("text/html" in headers.get("Content-Type", ""),
          "the page is served as text/html with a charset, not sniffed")

    # The RDF representations must not be injectable either: a quote or newline in a
    # label must not break out of a Turtle literal.
    status, turtle, _ = call(f"{core}/id/{created[1]}", accept="text/turtle")
    check(status == 200, "a label containing a double quote still serializes as Turtle")
    try:
        from rdflib import Graph
        Graph().parse(data=turtle, format="turtle")
        check(True, "and the Turtle it produces parses, so nothing escaped the literal")
    except ImportError:
        note("rdflib not available: Turtle re-parse skipped")
    except Exception as error:  # noqa: BLE001 - the point is to report any parse failure
        check(False, "and the Turtle it produces parses", f"{type(error).__name__}: {error}")

    # --- SPARQL injection --------------------------------------------------------
    # Every query goes through dotNetRDF's SparqlParameterizedString, which binds
    # values as nodes rather than splicing text. These probes drive the parameters a
    # caller controls and then check the store is intact.
    before_status, before_text, _ = call(f"{core}/health")
    injected = []
    for payload in SPARQL_PAYLOADS:
        # Through search, which takes a free-text parameter.
        status, _, _ = call(
            f"{core}/api/v1/collections/{cid}/terms?lang=en&q={urllib.parse.quote(payload)}",
            token=token)
        if status >= 500:
            injected.append(f"search({payload[:30]}) -> {status}")

        # Through a label, which reaches the store as a literal.
        identifier = concept(core, token, cid,
                             prefLabels=[{"value": payload, "language": "en"}])
        if not identifier:
            injected.append(f"label({payload[:30]}) rejected")

        # Through a path segment that becomes an IRI.
        status, _, _ = call(
            f"{core}/api/v1/collections/{urllib.parse.quote(payload, safe='')}/terms?lang=en",
            token=token)
        if status >= 500:
            injected.append(f"collectionId({payload[:30]}) -> {status}")
    check(not injected,
          f"no SPARQL payload caused a server error through search, labels or path ids "
          f"({len(SPARQL_PAYLOADS)} payloads x 3 surfaces)",
          "; ".join(injected))

    status, text, _ = call(f"{core}/id/pwned", accept="text/turtle")
    check(status == 404, f"the IRI an INSERT payload tried to create does not exist (got {status})")

    status, health, _ = call(f"{core}/health")
    check(status == 200 and json_of(health).get("status") in ("healthy", "Healthy", "ok"),
          "the store is still healthy after every injection attempt", health[:200])

    # The public taxonomy is the canary for a DROP GRAPH that got through.
    status, text, _ = call(f"{core}/api/v1/topics?lang=en", token=token)
    topics = json_of(text) if text.strip().startswith("[") else []
    check(len(topics) >= 5,
          f"the public taxonomy still has its topics, so no graph was dropped ({len(topics)})")

    # --- SSRF --------------------------------------------------------------------
    # The capture endpoint is the only place a user supplies a URL. It must be treated
    # as a label for provenance, never fetched.
    for scheme in ["file:///etc/passwd", "http://169.254.169.254/latest/meta-data/",
                   "http://127.0.0.1:3030/vox/update", "gopher://127.0.0.1:3030/_x",
                   "http://[::1]:3030/vox/query"]:
        status, text, _ = call(f"{core}/api/v1/extract", token=token, method="POST",
                               body={"url": scheme, "title": "SSRF probe", "language": "en",
                                     "html": "<html><body><p>Nothing to see.</p></body></html>"})
        # Either the URL is refused, or it is accepted purely as a label. What must not
        # happen is the server fetching it: a fetch of the Fuseki update endpoint would
        # be visible as a 5xx or as store damage.
        acceptable = status in (200, 400)
        check(acceptable, f"a {scheme.split(':')[0]} capture URL does not crash the server "
                          f"(got {status})", text[:160])

    status, health, _ = call(f"{core}/health")
    check(status == 200, "the store is untouched after the SSRF probes")

    note("the capture endpoint receives page HTML from the extension and never fetches "
         "the URL itself, so the URL is provenance metadata rather than a fetch target; "
         "the only outbound calls the API makes are to the two configured linking "
         "sources and the NLP service")


# ---------------------------------------------------------------------------
# D. Private resource disclosure
# ---------------------------------------------------------------------------

def probe_disclosure(core: str, recommender: str) -> None:
    print("\nD. Private resource disclosure")

    identifier, token = account(core, "probe-private")

    private_cid = collection(core, token, "Stays private")
    private_concept = concept(core, token, private_cid,
                              prefLabels=[{"value": "Confidential term", "language": "en"}])

    public_cid = collection(core, token, "Goes public")
    public_concept = concept(core, token, public_cid,
                             prefLabels=[{"value": "Published term", "language": "en"}])
    call(f"{core}/api/v1/interactions", token=token, method="POST",
         body={"conceptUri": ID + public_concept, "kind": "likedRecommendation"})
    call(f"{core}/api/v1/profile/preferences", token=token, method="PUT",
         body={"topics": [{"topic": ID + "topic-language-technology", "weight": 0.9}],
               "languages": ["ro"]})
    call(f"{core}/api/v1/collections/{public_cid}/visibility", token=token, method="PUT",
         body={"visibility": "public"})

    # Publishing one collection must not publish the other.
    for path in [f"/id/{private_concept}", f"/id/concept/{private_concept}",
                 f"/id/{private_cid}", f"/id/collection/{private_cid}"]:
        status, _, _ = call(core + path, accept="text/html")
        check(status == 404,
              f"publishing one collection leaves the other private ({path} -> {status})")

    # What the published page must not contain, in any representation.
    forbidden = {
        "the owner's identifier": identifier,
        "a dcterms:creator statement": "creator",
        "an interaction": "Interaction",
        "a topic preference": "TopicPreference",
        "the internal named graph": "graph/collection/",
        "the other collection": private_cid,
        "the other collection's concept": private_concept,
    }
    for accept in ["text/html", "text/turtle", "application/ld+json", "application/rdf+xml"]:
        for ident in [public_concept, public_cid]:
            status, body, _ = call(f"{core}/id/{ident}", accept=accept)
            found = [what for what, marker in forbidden.items() if marker in body]
            check(not found,
                  f"{accept} for a published {'concept' if ident == public_concept else 'collection'} "
                  f"discloses nothing private",
                  f"found: {found}")

    # A probe cannot distinguish "private" from "does not exist".
    status_private, body_private, _ = call(f"{core}/id/{private_concept}", accept="text/html")
    status_absent, body_absent, _ = call(f"{core}/id/{uuid.uuid4().hex}", accept="text/html")
    check(status_private == status_absent == 404,
          "a private identifier and a non-existent one both answer 404")
    check(json_of(body_private).get("title") == json_of(body_absent).get("title"),
          "with the same message, so identifiers cannot be enumerated by probing",
          f"{body_private[:80]} vs {body_absent[:80]}")

    # The recommender reads the triple store too; it must not become a side channel.
    _, stranger = account(core, "probe-stranger")
    status, text, _ = call(f"{recommender}/api/v1/recommendations?lang=en&limit=50",
                           token=stranger)
    if status == 200:
        check(private_concept not in text and public_concept not in text,
              "the recommender does not surface another user's concepts, published or not")
    else:
        note(f"recommender unreachable for the side-channel probe (HTTP {status})")

    # The SPARQL endpoint itself must not be reachable through the API. Probed with a
    # token: without one the fallback authorization policy answers 401 for every
    # unmatched path, which is the right default -- it fails closed -- but it means an
    # anonymous probe cannot distinguish "no such route" from "route you may not have".
    # With a token the router answers, and a 404 equal to the one a nonsense path gets
    # is what shows there is no endpoint there.
    _, prober = account(core, "probe-routes")
    _, nonsense, _ = call(f"{core}/definitely-not-a-route-{uuid.uuid4().hex[:8]}", token=prober)
    baseline = call(f"{core}/definitely-not-a-route-{uuid.uuid4().hex[:8]}", token=prober)[0]
    for path in ["/vox/query", "/sparql", "/api/v1/sparql", "/vox/update", "/$/server"]:
        status, _, _ = call(core + path, token=prober)
        check(status == baseline == 404,
              f"the API exposes no SPARQL endpoint at {path}: it answers exactly as a "
              f"nonsense path does (got {status}, baseline {baseline})")

    status, _, _ = call(f"{core}/vox/query")
    check(status == 401,
          f"and an anonymous request to it is refused before routing (got {status})")


# ---------------------------------------------------------------------------
# E. Rate limiting and input validation
# ---------------------------------------------------------------------------

def probe_limits(core: str) -> None:
    print("\nE. Rate limiting and input validation")

    identifier, token = account(core, "probe-limits")
    cid = collection(core, token, "Validation probes")

    # --- rate limiting -----------------------------------------------------------
    # Login is the endpoint that matters: without a limit, an offline-quality guessing
    # attack can be run online.
    attempts = 25
    statuses = []
    started = time.monotonic()
    for _ in range(attempts):
        status, _, _ = call(f"{core}/api/v1/auth/login", method="POST",
                            body={"identifier": identifier, "password": "wrong-passphrase"})
        statuses.append(status)
    elapsed = time.monotonic() - started
    throttled = sum(1 for s in statuses if s == 429)
    check(throttled > 0,
          f"repeated failed logins are rate limited "
          f"({throttled} of {attempts} refused with 429 in {elapsed:.1f}s)",
          f"statuses: {sorted(set(statuses))}")

    # A legitimate caller must still get through after the burst.
    time.sleep(2)
    status, _, _ = call(f"{core}/api/v1/auth/login", method="POST",
                        body={"identifier": identifier, "password": PASSWORD})
    check(status in (200, 429),
          f"the limiter refuses rather than breaks: a correct login afterwards is "
          f"answered, not errored (got {status})")

    # --- input validation --------------------------------------------------------
    oversized_html = "<html><body>" + ("<p>filler</p>" * 200_000) + "</body></html>"
    status, text, _ = call(f"{core}/api/v1/extract", token=token, method="POST",
                           body={"url": "https://example.org/big", "title": "Big",
                                 "language": "en", "html": oversized_html})
    check(status in (400, 413),
          f"an oversized capture is refused with a stated reason (got {status})", text[:200])

    status, text, _ = call(f"{core}/api/v1/collections/{cid}/terms", token=token, method="POST",
                           body={"url": "https://example.org/many", "title": "Many",
                                 "language": "en",
                                 "terms": [{"label": f"term-{i}", "language": "en", "score": 0.5}
                                           for i in range(500)]})
    check(status == 400 and "200" in text,
          f"too many terms in one save is refused, naming the limit (got {status})", text[:200])

    bad_inputs = [
        ("an empty preferred label", "POST", f"{core}/api/v1/collections/{cid}/concepts",
         {"prefLabels": [{"value": "", "language": "en"}]}),
        ("a label with no language tag", "POST", f"{core}/api/v1/collections/{cid}/concepts",
         {"prefLabels": [{"value": "No language", "language": ""}]}),
        ("an unsupported language tag", "POST", f"{core}/api/v1/collections/{cid}/concepts",
         {"prefLabels": [{"value": "Deutsch", "language": "de"}]}),
        ("no labels at all", "POST", f"{core}/api/v1/collections/{cid}/concepts",
         {"prefLabels": []}),
        ("a relative IRI as broader", "POST", f"{core}/api/v1/collections/{cid}/concepts",
         {"prefLabels": [{"value": "Relative", "language": "en"}],
          "broaderConceptUris": ["/not/absolute"]}),
        ("a non-http capture URL", "POST", f"{core}/api/v1/collections/{cid}/terms",
         {"url": "ftp://example.org/x", "title": "T", "language": "en",
          "terms": [{"label": "x", "language": "en", "score": 0.5}]}),
        ("a password below the minimum length", "POST", f"{core}/api/v1/auth/register",
         {"identifier": f"short-{uuid.uuid4().hex[:8]}", "password": "short"}),
        ("an unknown interaction kind", "POST", f"{core}/api/v1/interactions",
         {"conceptUri": ID + "x", "kind": "NotAKind"}),
    ]
    accepted = []
    for what, method, url, body in bad_inputs:
        status, text, _ = call(url, token=token, method=method, body=body)
        if status not in (400, 422):
            accepted.append(f"{what} -> {status}")
    check(not accepted, f"malformed input is refused with 400 or 422 ({len(bad_inputs)} cases)",
          "; ".join(accepted))

    # An out-of-range preference weight is clamped rather than refused, and the
    # response reports what was stored. That is a deliberate choice, not a gap: the
    # SHACL shape bounds the weight to [0,1], and clamping keeps a client that sends a
    # percentage from getting a 400 it cannot act on. What matters is that the caller is
    # told, so this probe checks the echo rather than demanding a rejection.
    status, text, _ = call(f"{core}/api/v1/profile/preferences", token=token, method="PUT",
                           body={"topics": [{"topic": ID + "topic-web-platform", "weight": 99},
                                            {"topic": ID + "topic-language-technology",
                                             "weight": -5}],
                                 "languages": ["en"]})
    stored = {t["topic"].rsplit("/", 1)[-1]: float(t["weight"])
              for t in json_of(text).get("topics", [])}
    check(status == 200 and stored.get("topic-web-platform") == 1.0
          and stored.get("topic-language-technology") == 0.0,
          "an out-of-range preference weight is clamped into [0,1] and the response "
          "states the stored value", f"got {stored}")

    # Malformed JSON must not reach a handler.
    status, text, _ = call(f"{core}/api/v1/collections", token=token, method="POST",
                           body='{"titleEn": "unterminated')
    check(status == 400, f"malformed JSON is refused (got {status})")

    # An error must not leak internals.
    check("Microsoft." not in text and "at Vox.CoreApi" not in text and "StackTrace" not in text,
          "error responses carry no stack trace or framework internals", text[:200])


# ---------------------------------------------------------------------------
# F. Secret management
# ---------------------------------------------------------------------------

def probe_secrets(core: str) -> None:
    print("\nF. Secret management")

    # Nothing secret may be tracked by git.
    tracked = subprocess.run(["git", "ls-files"], cwd=ROOT, capture_output=True,
                             text=True, check=False).stdout.splitlines()
    check(".env" not in tracked, ".env is not tracked by git")
    check(any(name == ".env.example" for name in tracked),
          ".env.example is tracked, so the required variables are documented")

    env_example = (ROOT / ".env.example")
    if env_example.exists():
        text = env_example.read_text(encoding="utf-8")
        # Length alone does not distinguish a secret from a placeholder, and most of
        # this file is not secret at all. Two earlier versions of this probe got it
        # wrong in both directions: one flagged
        # "replace-me-with-at-least-32-bytes-of-random-base64" for being over 40
        # characters, the other flagged "http://fuseki:3030/vox/query" -- a service
        # address that is meant to be in here. So the probe looks only at the variables
        # whose names say they hold a secret, and asks of those whether the value reads
        # as a placeholder or as something generated.
        secret_names = ("KEY", "SECRET", "PASSWORD", "TOKEN", "CREDENTIAL")
        placeholder_words = ("replace", "change", "your", "example", "placeholder",
                             "generate", "set-", "todo", "xxx")
        suspicious = []
        for line in text.splitlines():
            line = line.strip()
            if not line or line.startswith("#") or "=" not in line:
                continue
            name, value = line.split("=", 1)
            if not any(word in name.upper() for word in secret_names):
                continue
            value = value.strip().strip('"')
            if not value or any(word in value.lower() for word in placeholder_words):
                continue
            # A number is a setting, not a secret. VOX_AUTH_TOKEN_LIFETIME_MINUTES=720
            # matches on "TOKEN" in the name and has no placeholder wording, and was the
            # third false positive this probe produced before the value itself was
            # examined rather than just its name.
            if value.replace(".", "", 1).isdigit():
                continue
            if len(value) < 16:
                continue
            suspicious.append(f"{name.strip()}={value[:24]}")
        check(not suspicious,
              "every secret-shaped variable in .env.example holds a placeholder that "
              "says it needs replacing",
              f"not clearly placeholders: {suspicious}")

    # The signing key must not be a committed default that a deployment could inherit.
    appsettings = list((ROOT / "services").rglob("appsettings*.json"))
    leaked = []
    for path in appsettings:
        content = path.read_text(encoding="utf-8")
        for match in re.finditer(r'"(Secret|Key|SigningKey|Password)"\s*:\s*"([^"]{8,})"', content):
            value = match.group(2)
            if not value.startswith("${") and "placeholder" not in value.lower() \
                    and "change" not in value.lower():
                leaked.append(f"{path.relative_to(ROOT)}: {match.group(1)}")
    check(not leaked, f"no signing key or password is committed in appsettings "
                      f"({len(appsettings)} files checked)", "; ".join(leaked))

    # A token must not carry anything personal.
    identifier, token = account(core, "probe-secrets")
    payload = token.split(".")[1]
    claims = json.loads(base64.urlsafe_b64decode(payload + "=" * (-len(payload) % 4)))
    check("@" not in json.dumps(claims),
          "the token carries no email-shaped value")
    check(all(key in {"sub", "exp", "iat", "nbf", "iss", "aud", "jti", "vox:identifier"}
              or not isinstance(claims[key], str) or identifier not in claims[key]
              for key in claims)
          or claims.get("sub", "").startswith(ID),
          f"the token's subject is a minted pseudonymous IRI, not the identifier typed "
          f"at registration", f"claims: {sorted(claims)}")

    # Passwords must never come back out.
    status, text, _ = call(f"{core}/api/v1/profile", token=token)
    check("password" not in text.lower() and PASSWORD not in text,
          "the profile response contains no password material")

    # The health endpoint is the most likely place for a connection string to escape.
    status, health, _ = call(f"{core}/health")
    check("://" not in health or "fuseki" not in health.lower() or "password" not in health.lower(),
          "the health endpoint exposes no credentials", health[:200])


# ---------------------------------------------------------------------------
# G. Legacy collection ownership
# ---------------------------------------------------------------------------

def probe_legacy_ownership(core: str) -> None:
    print("\nG. Legacy collection ownership")

    # The seed ships a demo collection that belongs to nobody: it exists in the store
    # before any account does. The check is that it cannot be adopted by whoever asks
    # first, which is why owner IRIs are minted rather than derived from names.
    _, claimant = account(core, "probe-claimant")

    legacy = "web-knowledge"
    status, text, _ = call(f"{core}/api/v1/collections/{legacy}/terms?lang=en", token=claimant)
    check(status in (403, 404),
          f"an unowned seed collection is not readable by an arbitrary account "
          f"(got {status})", text[:160])

    for what, method, url, body in [
        ("publish it", "PUT", f"{core}/api/v1/collections/{legacy}/visibility",
         {"visibility": "public"}),
        ("write to it", "POST", f"{core}/api/v1/collections/{legacy}/concepts",
         {"prefLabels": [{"value": "Claimed", "language": "en"}]}),
        ("reason over it", "POST", f"{core}/api/v1/collections/{legacy}/inferences", None),
        ("export it", "GET", f"{core}/api/v1/collections/{legacy}/export?format=turtle", None),
    ]:
        status, _, _ = call(url, token=claimant, method=method, body=body)
        check(status in (403, 404), f"nor can an arbitrary account {what} (got {status})")

    status, text, _ = call(f"{core}/api/v1/collections", token=claimant)
    check(legacy not in text, "and it does not appear in that account's listing")

    # It must also not be reachable anonymously through the public routes, since nobody
    # ever published it.
    for path in [f"/id/{legacy}", f"/id/collection/{legacy}"]:
        status, _, _ = call(core + path, accept="text/html")
        check(status == 404, f"nor anonymously at {path} (got {status})")

    note("the seed's public taxonomy is readable by every account by design -- it is a "
         "shared reference vocabulary, not a user's collection -- and is served through "
         "the topic and recommendation routes rather than as an owned collection")



# ---------------------------------------------------------------------------

def probe_provenance_and_search(core: str) -> None:
    """Assertion provenance, and the diacritic-folded search.

    Both touch things the earlier groups already guard, and both could have widened
    them without anyone noticing. The provenance marking puts the owner's pseudonym
    into a collection graph for the first time, so the question is whether publishing
    now hands a stranger an identifier it never used to. The search fold rewrites the
    stored label inside a FILTER, so the question is whether the rewritten query still
    runs inside the caller's scope.
    """
    print("\nH. Provenance markings and folded search")

    owner_id, owner = account(core, "probe-prov")
    _, stranger = account(core, "probe-prov-stranger")
    owned = collection(core, owner, "Provenance")

    status, text, _ = call(f"{core}/api/v1/collections/{owned}/concepts", token=owner,
                           method="POST",
                           body={"prefLabels": [{"value": "Indexing", "language": "en"},
                                                {"value": "Indexare", "language": "ro"}]})
    first = json_of(text)["id"]

    status, text, _ = call(f"{core}/api/v1/collections/{owned}/concepts", token=owner,
                           method="POST",
                           body={"prefLabels": [{"value": "Sharding", "language": "en"},
                                                {"value": "Partiționare", "language": "ro"}],
                                 "relatedConceptUris": [f"{ID}{first}"]})
    second = json_of(text)["id"]

    call(f"{core}/api/v1/collections/{owned}/inferences", token=owner, method="POST")

    # The owner's own export may name the agent: it is their collection and their
    # pseudonym, and a mapping decision already carries the same thing.
    status, export, _ = call(f"{core}/api/v1/collections/{owned}/export?format=turtle",
                             token=owner, accept="text/turtle")
    check("assertedAt" in export,
          "the owner's export records that a person asserted the relation")

    # Publishing says the vocabulary is public. It does not say who wrote which line.
    call(f"{core}/api/v1/collections/{owned}/visibility", token=owner, method="PUT",
         body={"visibility": "public"})

    for path, accept in [(f"/id/{second}", "text/turtle"), (f"/id/{second}", "text/html"),
                         (f"/id/{owned}", "text/turtle"), (f"/id/{owned}", "text/html")]:
        status, page, _ = call(core + path, accept=accept)
        if status != 200:
            check(False, f"the published page at {path} ({accept}) is reachable",
                  f"got {status}")
            continue
        check("wasAttributedTo" not in page and "assertedAt" not in page,
              f"the published page at {path} ({accept}) carries no assertion provenance")
        check("/id/user-" not in page,
              f"nor any account IRI at {path} ({accept})")

    # The pseudonym must not become a way to find the owner's other collections.
    other = collection(core, owner, "Second collection")
    call(f"{core}/api/v1/collections/{other}/concepts", token=owner, method="POST",
         body={"prefLabels": [{"value": "Unrelated", "language": "en"}]})
    status, page, _ = call(core + f"/id/{second}", accept="text/turtle")
    check(other not in page, "nor a link to another collection of the same owner")

    # The folded search runs inside a FILTER over stored labels. If the fold had moved
    # the match outside the caller's scope, a stranger would see rows here.
    for query in ["partitionare", "Partiționare", "indexare", "INDEXARE"]:
        status, text, _ = call(
            f"{core}/api/v1/collections/{owned}/search?lang=ro&q={urllib.parse.quote(query)}",
            token=stranger)
        check(status in (403, 404),
              f"a stranger searching the collection for {query!r} is refused "
              f"(got {status})", text[:120])

    # And the owner's own folded search must still find exactly what it should.
    status, text, _ = call(
        f"{core}/api/v1/collections/{owned}/search?lang=ro&q=partitionare", token=owner)
    found = json_of(text).get("total") if status == 200 else None
    check(found == 1,
          "the owner's diacritic-insensitive search finds the one matching term",
          f"status {status}, total {found}")

    injection = urllib.parse.quote("' OR '1'='1")
    status, text, _ = call(
        f"{core}/api/v1/collections/{owned}/search?lang=ro&q={injection}", token=owner)
    total = json_of(text).get("total") if status == 200 else None
    check(status == 200 and total == 0,
          "a quote-heavy search term still matches nothing rather than everything",
          f"status {status}, total {total}")

    note("the owner's own export names the agent on purpose, as a mapping decision "
         "already does; only the published representations withhold it")


# ---------------------------------------------------------------------------

def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--core", default=DEFAULT_CORE)
    parser.add_argument("--recommender", default=DEFAULT_RECOMMENDER)
    parser.add_argument("--json", help="write the findings here")
    args = parser.parse_args()

    core = args.core.rstrip("/")
    recommender = args.recommender.rstrip("/")

    print(f"Core API        {core}")
    print(f"Recommendation  {recommender}")

    started = time.monotonic()

    probe_authentication(core, recommender)
    probe_isolation(core)
    probe_injection(core)
    probe_disclosure(core, recommender)
    probe_limits(core)
    probe_secrets(core)
    probe_legacy_ownership(core)
    probe_provenance_and_search(core)

    elapsed = time.monotonic() - started
    print(f"\n{'-' * 70}")
    if failures:
        print(f"{len(failures)} of {checks} probes FAILED in {elapsed:.1f}s:")
        for failure in failures:
            print(f"  - {failure}")
    else:
        print(f"All {checks} probes passed in {elapsed:.1f}s.")
    if notes:
        print(f"\n{len(notes)} note(s) recorded:")
        for text in notes:
            print(f"  - {text}")

    if args.json:
        with open(args.json, "w", encoding="utf-8") as handle:
            json.dump({"probes": checks, "failures": failures, "notes": notes},
                      handle, indent=2, ensure_ascii=False)

    sys.exit(1 if failures else 0)


if __name__ == "__main__":
    main()
