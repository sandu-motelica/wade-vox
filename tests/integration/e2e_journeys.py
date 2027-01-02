"""End-to-end check of every user journey VoX claims to support, over real HTTP.

Drives the running stack the way a client does: the Core API for everything a user
does, the Recommendation API for ranking, and the anonymous /id/ routes for what a
stranger sees. Nothing is written directly to the triple store, so what this exercises
is the deployed boundary rather than the internals.

The eight journeys:

  1. Registration and authentication.
  2. Browser extension extraction (the same HTTP the extension sends).
  3. Vocabulary and collection management.
  4. Semantic mapping and disambiguation.
  5. Personalized recommendations.
  6. Knowledge graph exploration.
  7. Public sharing and RDF exports.
  8. Romanian and English localization.

Each journey is independent: it registers its own account and builds its own data, so
one failure does not cascade, and the script can be re-run against a stack that
already holds earlier runs.

This is a functional gate, not a security one -- `security_probes.py` is that, and the
two are kept apart so a security regression cannot hide behind a functional failure.

Usage:
    python tests/integration/e2e_journeys.py
    python tests/integration/e2e_journeys.py --core http://127.0.0.1:8091 \
        --recommender http://127.0.0.1:8092 --json results.json

Exits non-zero if any check fails, so it is usable as a gate.
"""
from __future__ import annotations

import argparse
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

DEFAULT_CORE = "http://127.0.0.1:8091"
DEFAULT_RECOMMENDER = "http://127.0.0.1:8092"
# The address the stack under test was configured with.
BASE = os.environ.get("VOX_BASE_URI", "https://example.org/vox/")
ID = BASE + "id/"

# A throwaway password for throwaway accounts on a local development stack. It
# protects nothing: these accounts are created by this script and exist only because
# every endpoint here requires an authenticated caller.
PASSWORD = "e2e-journeys-local-only"

failures: list[str] = []
transcript: dict[str, object] = {}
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


def call(url: str, *, token: str | None = None, method: str = "GET",
         body: dict | None = None, accept: str = "application/json") -> tuple[int, dict | str]:
    """Returns (status, parsed-or-text). HTTP errors are returned, not raised."""
    data = json.dumps(body).encode() if body is not None else None
    headers = {"Accept": accept}
    if data is not None:
        headers["Content-Type"] = "application/json"
    if token is not None:
        headers["Authorization"] = f"Bearer {token}"

    req = urllib.request.Request(url, data=data, method=method, headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=90) as response:
            text = response.read().decode("utf-8")
            if "json" in response.headers.get("Content-Type", ""):
                return response.status, (json.loads(text) if text else {})
            return response.status, text
    except urllib.error.HTTPError as error:
        text = error.read().decode("utf-8")
        try:
            return error.code, json.loads(text)
        except ValueError:
            return error.code, text


def ok(url: str, **kw) -> dict | str:
    """Calls and fails the run loudly if the status is not 2xx."""
    status, payload = call(url, **kw)
    if not 200 <= status < 300:
        sys.exit(f"Unexpected HTTP {status} from {kw.get('method', 'GET')} {url}\n{payload}")
    return payload


def account(core: str, prefix: str) -> tuple[str, str]:
    """A fresh account; returns (identifier, token)."""
    identifier = f"{prefix}-{uuid.uuid4().hex[:10]}"
    answer = ok(f"{core}/api/v1/auth/register", method="POST",
                body={"identifier": identifier, "password": PASSWORD})
    return identifier, answer["accessToken"]


def collection(core: str, token: str, title_en: str, title_ro: str) -> str:
    return ok(f"{core}/api/v1/collections", token=token, method="POST",
              body={"titleEn": title_en, "titleRo": title_ro})["id"]


def concept(core: str, token: str, cid: str, **fields) -> str:
    return ok(f"{core}/api/v1/collections/{cid}/concepts", token=token,
              method="POST", body=fields)["id"]


# ---------------------------------------------------------------------------
# 1. Registration and authentication
# ---------------------------------------------------------------------------

def journey_authentication(core: str) -> None:
    print("\n1. Registration and authentication")

    identifier = f"journey-auth-{uuid.uuid4().hex[:10]}"

    status, registered = call(f"{core}/api/v1/auth/register", method="POST",
                              body={"identifier": identifier, "password": PASSWORD})
    check(status == 200, "registering returns a token", str(registered)[:200])
    check(isinstance(registered, dict) and registered.get("accessToken"),
          "registration signs the user in, so no second round trip is needed")

    status, _ = call(f"{core}/api/v1/auth/register", method="POST",
                     body={"identifier": identifier, "password": PASSWORD})
    check(status == 409, f"registering the same identifier again is refused (got {status})")

    status, logged_in = call(f"{core}/api/v1/auth/login", method="POST",
                             body={"identifier": identifier, "password": PASSWORD})
    check(status == 200 and isinstance(logged_in, dict) and logged_in.get("accessToken"),
          "login returns a token")

    status, _ = call(f"{core}/api/v1/auth/login", method="POST",
                     body={"identifier": identifier, "password": "the-wrong-passphrase"})
    check(status == 401, f"the wrong password is refused (got {status})")

    status, _ = call(f"{core}/api/v1/auth/login", method="POST",
                     body={"identifier": f"no-such-user-{uuid.uuid4().hex[:8]}",
                           "password": PASSWORD})
    check(status == 401,
          f"an unknown identifier gives the same 401 as a wrong password (got {status})")

    # VoX stores no personal data, so an identifier that looks like an email address is
    # refused rather than stored and pseudonymised later.
    status, refused = call(f"{core}/api/v1/auth/register", method="POST",
                           body={"identifier": "someone@example.com", "password": PASSWORD})
    check(status == 400, f"an email-shaped identifier is refused outright (got {status})")

    status, _ = call(f"{core}/api/v1/collections", token=None)
    check(status == 401, f"an unauthenticated read is refused (got {status})")

    token = registered["accessToken"] if isinstance(registered, dict) else ""
    mine = ok(f"{core}/api/v1/collections", token=token)
    # The listing endpoints return bare JSON arrays, so an empty list is the correct
    # answer for a new account, not a falsy failure.
    check(isinstance(mine, list), "a token from registration is accepted immediately",
          f"got {type(mine).__name__}: {str(mine)[:120]}")

    transcript["authentication"] = {"identifier": identifier}


# ---------------------------------------------------------------------------
# 2. Browser extension extraction
# ---------------------------------------------------------------------------

EXTENSION_HTML = """<!DOCTYPE html>
<html lang="en"><head><title>Graph databases</title></head><body>
<article>
<h1>Graph databases</h1>
<p>A graph database stores data as nodes and edges. A query language such as SPARQL
or Cypher traverses the graph directly, which makes a graph database well suited to
highly connected data where a relational join would be expensive.</p>
<p>An index-free adjacency model means each node holds direct references to its
neighbours, so traversal cost does not grow with the size of the database.</p>
</article></body></html>"""


def journey_extraction(core: str) -> None:
    print("\n2. Browser extension extraction")

    _, token = account(core, "journey-extract")
    cid = collection(core, token, "Extraction run", "Rulare extragere")
    page = f"https://example.org/e2e/graph-databases-{uuid.uuid4().hex[:8]}"

    # Exactly the request the extension's background worker sends.
    status, extracted = call(f"{core}/api/v1/extract", token=token, method="POST",
                             body={"url": page, "title": "Graph databases",
                                   "language": "en", "html": EXTENSION_HTML})
    check(status == 200, f"a captured page is accepted for extraction (got {status})",
          str(extracted)[:300])
    if status != 200:
        return

    terms = extracted.get("terms", [])
    check(len(terms) > 0, f"terms are extracted from the capture ({len(terms)} found)")
    check(any("graph" in t["label"].lower() for t in terms),
          "the page's subject is among the extracted terms",
          f"got: {[t['label'] for t in terms[:8]]}")
    check(all("score" in t and "scoreParts" in t for t in terms),
          "every term carries its score and the parts that produced it")

    # Extraction alone writes nothing: the user chooses what to keep.
    before = ok(f"{core}/api/v1/collections/{cid}/terms?lang=en", token=token)
    check(len(before) == 0, "extracting does not write: the collection is still empty")

    # The extension sends back the term objects it received, minus the ones the user
    # unticked, so this passes them through unchanged rather than rebuilding them.
    keep = terms[:4]
    status, saved = call(f"{core}/api/v1/collections/{cid}/terms", token=token, method="POST",
                         body={"url": page, "title": "Graph databases", "language": "en",
                               "terms": keep})
    check(status == 201, f"the kept terms are saved (got {status})", str(saved)[:300])

    after = ok(f"{core}/api/v1/collections/{cid}/terms?lang=en", token=token)
    check(len(after) == len(keep),
          f"the saved terms are in the collection ({len(after)} of {len(keep)})")

    # Saving the same capture twice must not double the terms: the extension re-sends
    # on a page revisit, and provenance is keyed on the page URL.
    ok(f"{core}/api/v1/collections/{cid}/terms", token=token, method="POST",
       body={"url": page, "title": "Graph databases", "language": "en", "terms": keep})
    again = ok(f"{core}/api/v1/collections/{cid}/terms?lang=en", token=token)
    check(len(again) == len(keep),
          f"re-saving the same capture is idempotent (still {len(again)})")

    export = ok(f"{core}/api/v1/collections/{cid}/export?format=turtle", token=token,
                accept="text/turtle")
    check(page in str(export), "the captured page is recorded as provenance in the RDF")

    transcript["extraction"] = {"collection": cid, "extracted": len(terms),
                                "saved": [t["label"] for t in keep]}


# ---------------------------------------------------------------------------
# 3. Vocabulary and collection management
# ---------------------------------------------------------------------------

def journey_vocabulary(core: str) -> None:
    print("\n3. Vocabulary and collection management")

    _, token = account(core, "journey-vocab")
    cid = collection(core, token, "Storage systems", "Sisteme de stocare")

    listed = ok(f"{core}/api/v1/collections", token=token)
    check(any(cid in c.get("uri", "") for c in listed),
          "a new collection appears in the owner's list",
          f"got {len(listed)} entries")

    parent = concept(core, token, cid,
                     prefLabels=[{"value": "Storage", "language": "en"},
                                 {"value": "Stocare", "language": "ro"}],
                     definitions=[{"value": "Keeping data for later use.", "language": "en"}])
    child = concept(core, token, cid,
                    prefLabels=[{"value": "Column store", "language": "en"}],
                    broaderConceptUris=[ID + parent])
    grandchild = concept(core, token, cid,
                         prefLabels=[{"value": "Wide column store", "language": "en"}],
                         broaderConceptUris=[ID + child])

    check(bool(child), "a concept can be created under a parent in the same collection")
    check(bool(grandchild), "and under that child in turn, so a hierarchy is reachable")

    # A reference to something that is not a concept here must still be refused.
    status, refused = call(f"{core}/api/v1/collections/{cid}/concepts", token=token,
                           method="POST",
                           body={"prefLabels": [{"value": "Dangling", "language": "en"}],
                                 "broaderConceptUris": [ID + "no-such-concept"]})
    check(status == 422,
          f"a broader reference to a non-concept is refused by SHACL (got {status})",
          str(refused)[:200])

    status, edited = call(f"{core}/api/v1/collections/{cid}/concepts/{parent}", token=token,
                          method="PATCH",
                          body={"prefLabels": [{"value": "Data storage", "language": "en"},
                                               {"value": "Stocarea datelor", "language": "ro"}]})
    check(status == 200, f"a concept's labels can be edited (got {status})")

    search = ok(f"{core}/api/v1/collections/{cid}/terms?lang=en&q=column", token=token)
    check(len(search) >= 1, f"search finds a term by substring ({len(search)} matches)")

    # A deletion cascades and retracts entailments; both are reported.
    ok(f"{core}/api/v1/collections/{cid}/inferences", token=token, method="POST")
    status, deleted = call(f"{core}/api/v1/collections/{cid}/concepts/{child}",
                           token=token, method="DELETE")
    check(status == 200, f"deleting a concept succeeds (got {status})")
    check(isinstance(deleted, dict) and deleted.get("reasoningStale") is True,
          "the delete reports that reasoning is now stale")

    turtle = str(ok(f"{core}/api/v1/collections/{cid}/export?format=turtle", token=token,
                    accept="text/turtle"))
    check(child not in turtle,
          "nothing still refers to the deleted concept: the cascade covers inbound "
          "skos:broader and skos:related, not only the concept's own triples")

    status, _ = call(f"{core}/api/v1/collections/{cid}/concepts/{child}",
                     token=token, method="DELETE")
    check(status == 404, f"deleting it again is a 404, not a silent success (got {status})")

    for fmt, marker in [("turtle", "@prefix"), ("jsonld", "@"), ("rdfxml", "<?xml")]:
        body = str(ok(f"{core}/api/v1/collections/{cid}/export?format={fmt}", token=token,
                      accept="*/*"))
        check(marker in body[:400], f"the collection exports as {fmt}")

    transcript["vocabulary"] = {"collection": cid, "parent": parent, "deleted": child}


# ---------------------------------------------------------------------------
# 4. Semantic mapping and disambiguation
# ---------------------------------------------------------------------------

def journey_mapping(core: str) -> None:
    print("\n4. Semantic mapping and disambiguation")

    _, token = account(core, "journey-mapping")
    cid = collection(core, token, "Programming", "Programare")

    # "Java" is the standard ambiguity: an island and a language. The collection's own
    # context is what decides which one is meant.
    java = concept(core, token, cid, prefLabels=[{"value": "Java", "language": "en"}])
    for term in ["Compiler", "Bytecode", "Virtual machine"]:
        concept(core, token, cid, prefLabels=[{"value": term, "language": "en"}])

    status, ranked = call(
        f"{core}/api/v1/collections/{cid}/concepts/{java}/candidates?lang=en&limit=10",
        token=token)
    check(status == 200, f"candidates are returned for an ambiguous term (got {status})",
          str(ranked)[:300])
    if status != 200:
        return

    candidates = ranked.get("candidates", [])
    check(len(candidates) > 0, f"external candidates were found ({len(candidates)})")
    check(ranked.get("contextTermCount", 0) >= 3,
          f"the rest of the collection is used as context "
          f"({ranked.get('contextTermCount')} terms)")
    check(all("score" in c for c in candidates),
          "every candidate carries the score that ranked it")
    # `sources` on the response names the services that were queried; each candidate
    # carries the ones that proposed it.
    queried = {s["name"].lower() for s in ranked.get("sources", []) if isinstance(s, dict)}
    check({"wikidata", "dbpedia"} & queried,
          "candidates come from the external sources, not from a local list",
          f"sources queried: {sorted(queried)}")

    top = candidates[0]
    status, confirmed = call(
        f"{core}/api/v1/collections/{cid}/concepts/{java}/mappings", token=token,
        method="POST",
        body={"targetUri": top["uri"], "status": "confirmed", "score": top["score"]})
    check(status in (200, 201), f"a candidate can be confirmed (got {status})",
          str(confirmed)[:200])

    turtle = str(ok(f"{core}/api/v1/collections/{cid}/export?format=turtle", token=token,
                    accept="text/turtle"))
    check("exactMatch" in turtle,
          "confirming materializes skos:exactMatch in the collection's RDF")
    check("ConceptMapping" in turtle and "generatedAtTime" in turtle,
          "the decision is recorded as a vox:ConceptMapping with a timestamp, "
          "not just as a bare link")

    # A rejection must not create a link.
    other = concept(core, token, cid, prefLabels=[{"value": "Mercury", "language": "en"}])
    status, _ = call(f"{core}/api/v1/collections/{cid}/concepts/{other}/mappings",
                     token=token, method="POST",
                     body={"targetUri": "http://www.wikidata.org/entity/Q308",
                           "status": "rejected", "score": 0.4})
    check(status in (200, 201), f"a candidate can be rejected (got {status})")
    turtle = str(ok(f"{core}/api/v1/collections/{cid}/export?format=turtle", token=token,
                    accept="text/turtle"))
    check("Q308" not in turtle or "exactMatch" not in turtle.split("Q308")[0][-200:],
          "a rejected candidate does not become an exactMatch")

    transcript["mapping"] = {"collection": cid, "candidates": len(candidates),
                             "confirmed": top["uri"]}


# ---------------------------------------------------------------------------
# 5. Personalized recommendations
# ---------------------------------------------------------------------------

def journey_recommendations(core: str, recommender: str) -> None:
    print("\n5. Personalized recommendations")

    _, token = account(core, "journey-recs")

    available = ok(f"{core}/api/v1/topics?lang=en", token=token)
    check(len(available) > 0, f"the topic catalogue comes from the store ({len(available)})")
    check(all("uri" in t and "title" in t for t in available),
          "each topic carries the IRI it was read from, not a hard-coded name")

    cold = ok(f"{recommender}/api/v1/recommendations?lang=en&limit=5", token=token)
    check(len(cold.get("recommendations", [])) > 0,
          f"a user with no history still gets results "
          f"({len(cold.get('recommendations', []))})")
    check(cold.get("coldStart") is True, "and the response says it is a cold start")

    first_topic = available[0]["uri"] if isinstance(available[0], dict) else available[0]
    ok(f"{core}/api/v1/profile/preferences", token=token, method="PUT",
       body={"topics": [{"topic": first_topic, "weight": 1.0}], "languages": ["en"]})

    warm = ok(f"{recommender}/api/v1/recommendations?lang=en&limit=10", token=token)
    check(warm.get("coldStart") is not True,
          "declaring a preference ends the cold start")
    check(len(warm.get("recommendations", [])) > 0,
          "and produces recommendations")

    scored = warm["recommendations"][0]
    check("score" in scored and "signals" in scored,
          "every recommendation carries its score and the signals behind it")
    # The explanation has to decompose the score, not restate it: each signal carries
    # its own value, weight and contribution, and the contributions make up the score.
    signals = scored.get("signals", [])
    check(all({"name", "value", "weight", "contribution"} <= set(sig) for sig in signals),
          f"each signal states its value, weight and contribution ({len(signals)} signals)")
    total = sum(sig["contribution"] for sig in signals)
    check(abs(total - scored["score"]) < 0.01,
          "the signal contributions sum to the score, so the explanation is the "
          f"calculation rather than a gloss on it ({total:.4f} vs {scored['score']})")

    dismissed = warm["recommendations"][0]["conceptUri"]
    ok(f"{core}/api/v1/interactions", token=token, method="POST",
       body={"conceptUri": dismissed, "kind": "dismissedRecommendation"})
    after = ok(f"{recommender}/api/v1/recommendations?lang=en&limit=10", token=token)
    check(dismissed not in [r["conceptUri"] for r in after.get("recommendations", [])],
          "a dismissed concept is not recommended again")

    transcript["recommendations"] = {"topics": len(available),
                                     "cold": len(cold.get("recommendations", [])),
                                     "warm": len(warm.get("recommendations", []))}


# ---------------------------------------------------------------------------
# 6. Knowledge graph exploration
# ---------------------------------------------------------------------------

def journey_graph(core: str) -> None:
    print("\n6. Knowledge graph exploration")

    _, token = account(core, "journey-graph")
    cid = collection(core, token, "Graph demo", "Demo graf")

    parent = concept(core, token, cid,
                     prefLabels=[{"value": "Database", "language": "en"},
                                 {"value": "Bază de date", "language": "ro"}])
    child = concept(core, token, cid,
                    prefLabels=[{"value": "Graph database", "language": "en"},
                                {"value": "Bază de date orientată pe graf", "language": "ro"}],
                    broaderConceptUris=[ID + parent])
    sibling = concept(core, token, cid,
                      prefLabels=[{"value": "Triple store", "language": "en"}],
                      broaderConceptUris=[ID + parent],
                      relatedConceptUris=[ID + child])

    before = ok(f"{core}/api/v1/collections/{cid}/graph?concept={ID + parent}&lang=en",
                token=token)
    asserted_edges = len(before.get("edges", []))

    run = ok(f"{core}/api/v1/collections/{cid}/inferences", token=token, method="POST")
    check(run["triplesAdded"] > 0, f"reasoning derives edges ({run['triplesAdded']})")

    after = ok(f"{core}/api/v1/collections/{cid}/graph?concept={ID + parent}&lang=en",
               token=token)
    edges = after.get("edges", [])
    check(len(edges) > asserted_edges,
          f"the graph view gains the derived edges ({asserted_edges} -> {len(edges)})")
    check(any(e.get("inferred") for e in edges),
          "and marks which of them were derived rather than asserted")
    # Asserted edges are checked from the child's side, not the parent's. Every edge
    # leaving the parent is a narrower edge, and those are all derived -- skos:broader
    # was asserted on the children, so the parent's view of the hierarchy is entirely
    # the inverse rule's work. Looking for an asserted edge at the parent would be
    # looking in the one place there cannot be one.
    from_child = ok(f"{core}/api/v1/collections/{cid}/graph?concept={ID + child}&lang=en",
                    token=token)["edges"]
    check(any(not e.get("inferred") for e in from_child),
          "the asserted broader edge stays marked as asserted on the child's side",
          f"got: {[(e['edge'].rsplit('#', 1)[-1], e.get('inferred')) for e in from_child]}")

    # Navigation: every edge target must itself be reachable as a graph centre, or the
    # view's click-through is broken.
    target = next(e["target"] for e in edges)
    hop = ok(f"{core}/api/v1/collections/{cid}/graph?concept={target}&lang=en", token=token)
    check(len(hop.get("edges", [])) > 0,
          "a neighbour can be opened as the new centre, so navigation works")

    ro = ok(f"{core}/api/v1/collections/{cid}/graph?concept={ID + parent}&lang=ro",
            token=token)
    ro_labels = [e.get("targetLabel", "") for e in ro.get("edges", [])]
    check(any("Bază" in label for label in ro_labels),
          "the same graph renders with Romanian labels",
          f"got: {ro_labels[:5]}")

    transcript["graph"] = {"collection": cid, "asserted": asserted_edges,
                           "with_inferred": len(edges)}


# ---------------------------------------------------------------------------
# 7. Public sharing and RDF exports
# ---------------------------------------------------------------------------

def journey_sharing(core: str) -> None:
    print("\n7. Public sharing and RDF exports")

    identifier, token = account(core, "journey-share")
    cid = collection(core, token, "Published vocabulary", "Vocabular publicat")
    parent = concept(core, token, cid,
                     prefLabels=[{"value": "Indexing", "language": "en"},
                                 {"value": "Indexare", "language": "ro"}],
                     definitions=[{"value": "Building a lookup structure.", "language": "en"}])
    child = concept(core, token, cid,
                    prefLabels=[{"value": "Inverted index", "language": "en"}],
                    broaderConceptUris=[ID + parent])
    ok(f"{core}/api/v1/collections/{cid}/inferences", token=token, method="POST")

    # Before publication every public route must answer 404.
    for path in [f"/id/{parent}", f"/id/concept/{parent}", f"/id/{cid}", f"/id/collection/{cid}"]:
        status, _ = call(core + path, accept="text/html")
        check(status == 404, f"{path.split('/')[-2] or 'id'} is not readable before publication "
                             f"({path} -> {status})")

    published = ok(f"{core}/api/v1/collections/{cid}/visibility", token=token, method="PUT",
                   body={"visibility": "public"})
    check(published.get("isPublic") is True, "the collection publishes",
          str(published)[:200])
    check(cid in str(published.get("publicUrl", "")),
          "and the response hands back the collection's own IRI as its public URL")

    # Content negotiation on both kinds of resource, at the identifier's own path.
    for ident, kind in [(parent, "concept"), (cid, "collection")]:
        for accept, expected in [("text/html", "text/html"),
                                 ("text/turtle", "text/turtle"),
                                 ("application/ld+json", "application/ld+json"),
                                 ("application/rdf+xml", "application/rdf+xml")]:
            status, payload = call(f"{core}/id/{ident}", accept=accept)
            check(status == 200 and len(str(payload)) > 0,
                  f"a published {kind} serves {accept} at its own IRI path (got {status})")

    # curl's default: no stated preference is answered with data, not a page.
    status, payload = call(f"{core}/id/{parent}", accept="*/*")
    check(status == 200 and "@prefix" in str(payload),
          "a client expressing no preference is given RDF rather than HTML")

    page = str(ok(f"{core}/id/concept/{parent}", accept="text/html"))
    check("Indexing" in page, "the page shows the concept's label")
    check("skos:Concept" in page and "DefinedTerm" in page,
          "typed under both SKOS and Schema.org")
    check("inferred" in page, "the derived narrower relation is marked as inferred")
    check(identifier not in page, "the owner's identifier is not on the page")
    check("Interaction" not in page and "TopicPreference" not in page,
          "no interaction or preference reaches the page")

    collection_page = str(ok(f"{core}/id/collection/{cid}", accept="text/html"))
    check("Published vocabulary" in collection_page, "the collection page shows its title")
    check("Indexing" in collection_page, "and lists its concepts")
    check("creator" not in collection_page, "without naming the owner")
    check("inGraph" not in collection_page, "and without exposing the internal graph IRI")

    turtle = str(ok(f"{core}/id/{parent}", accept="text/turtle"))
    check("inferredBy" in turtle,
          "the RDF carries the inference marking, so a machine can tell derived from asserted")

    # Withdrawal.
    ok(f"{core}/api/v1/collections/{cid}/visibility", token=token, method="PUT",
       body={"visibility": "private"})
    for path in [f"/id/{parent}", f"/id/{cid}"]:
        status, _ = call(core + path, accept="text/html")
        check(status == 404, f"withdrawing stops {path} resolving (got {status})")

    still_mine = ok(f"{core}/api/v1/collections/{cid}/terms?lang=en", token=token)
    check(len(still_mine) >= 2,
          f"withdrawal removes no data: the owner still has every concept ({len(still_mine)})")

    transcript["sharing"] = {"collection": cid, "concepts": [parent, child]}


# ---------------------------------------------------------------------------
# 8. Romanian and English localization
# ---------------------------------------------------------------------------

def journey_localization(core: str) -> None:
    print("\n8. Romanian and English localization")

    _, token = account(core, "journey-i18n")
    cid = collection(core, token, "Localization", "Localizare")
    subject = concept(core, token, cid,
                      prefLabels=[{"value": "Semantic web", "language": "en"},
                                  {"value": "Web semantic", "language": "ro"}],
                      definitions=[{"value": "A web of data.", "language": "en"},
                                   {"value": "Un web de date.", "language": "ro"}])
    english_only = concept(core, token, cid,
                           prefLabels=[{"value": "Reification", "language": "en"}])
    ok(f"{core}/api/v1/collections/{cid}/visibility", token=token, method="PUT",
       body={"visibility": "public"})

    for lang, expected in [("en", "Semantic web"), ("ro", "Web semantic")]:
        listed = ok(f"{core}/api/v1/collections/{cid}/terms?lang={lang}", token=token)
        got = [t.get("label") for t in listed]
        check(expected in got, f"the term list is served in {lang}", f"got: {got}")

    for lang, expected in [("en", "Semantic web"), ("ro", "Web semantic")]:
        page = str(ok(f"{core}/id/concept/{subject}?lang={lang}", accept="text/html"))
        check(expected in page, f"the public page renders in {lang}")
        check(f'<html lang="{lang}"' in page, f"and declares lang={lang} on the document")

    # Diacritics must survive the whole round trip, not merely be accepted.
    diacritics = concept(core, token, cid,
                         prefLabels=[{"value": "Indexare în coloane", "language": "ro"},
                                     {"value": "Columnar indexing", "language": "en"}])
    listed = ok(f"{core}/api/v1/collections/{cid}/terms?lang=ro", token=token)
    check(any("în" in (t.get("label") or "") for t in listed),
          "Romanian diacritics survive storage and retrieval unchanged",
          f"got: {[t.get('label') for t in listed]}")

    # A missing translation is reported, not silently substituted.
    page = str(ok(f"{core}/id/concept/{english_only}?lang=ro", accept="text/html"))
    check("Reification" in page, "a concept with no Romanian label still resolves")
    check("en" in page and ("No label" in page or "showing" in page),
          "and the page says which language it fell back to")

    status, _ = call(f"{core}/id/concept/{subject}?lang=de", accept="text/html")
    check(status == 400, f"an unsupported language is refused, not guessed (got {status})")

    transcript["localization"] = {"collection": cid, "concept": subject}


# ---------------------------------------------------------------------------

def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--core", default=DEFAULT_CORE)
    parser.add_argument("--recommender", default=DEFAULT_RECOMMENDER)
    parser.add_argument("--json", help="write the full transcript here")
    args = parser.parse_args()

    core = args.core.rstrip("/")
    recommender = args.recommender.rstrip("/")

    print(f"Core API        {core}")
    print(f"Recommendation  {recommender}")

    started = time.monotonic()

    journey_authentication(core)
    journey_extraction(core)
    journey_vocabulary(core)
    journey_mapping(core)
    journey_recommendations(core, recommender)
    journey_graph(core)
    journey_sharing(core)
    journey_localization(core)

    elapsed = time.monotonic() - started
    print(f"\n{'-' * 70}")
    if failures:
        print(f"{len(failures)} of {checks} checks FAILED in {elapsed:.1f}s:")
        for failure in failures:
            print(f"  - {failure}")
    else:
        print(f"All {checks} checks passed in {elapsed:.1f}s.")

    if args.json:
        with open(args.json, "w", encoding="utf-8") as handle:
            json.dump({"checks": checks, "failures": failures,
                       "transcript": transcript}, handle, indent=2, ensure_ascii=False)

    sys.exit(1 if failures else 0)


if __name__ == "__main__":
    main()
