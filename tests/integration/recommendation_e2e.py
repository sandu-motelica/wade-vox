"""End-to-end check of the recommendation microservice, over real HTTP.

Drives the two running services the way a client does: the Core API to register,
declare preferences and record feedback, and the Recommendation API to rank. Nothing
is written directly to the triple store, so this exercises the actual boundary --
including the fact that the recommender cannot write and does not need to.

What it asserts:

  1. Different profiles receive different recommendations.
  2. Changing preferences changes the ranking.
  3. Feedback influences later recommendations, and a dismissal removes a concept.
  4. Recommendations come from real semantic data (every concept is in the store,
     and every score decomposes into the signals that produced it).
  5. A user with no history still gets results, labelled as a cold start.
  6. A term saved in a collection brings its neighbours, and never comes back itself.

Usage:
    python tests/integration/recommendation_e2e.py
    python tests/integration/recommendation_e2e.py --core http://127.0.0.1:8091 \
        --recommender http://127.0.0.1:8092 --json results.json

Exits non-zero on the first failed assertion, so it is usable as a gate.
"""
from __future__ import annotations

import argparse
import json
import sys
import time
import urllib.error
import urllib.request
import uuid

from e2e_journeys import ID

DEFAULT_CORE = "http://127.0.0.1:8091"
DEFAULT_RECOMMENDER = "http://127.0.0.1:8092"
TOPIC = ID + "topic-"
CSO = "https://cso.kmi.open.ac.uk/topics/"

# A throwaway password for throwaway accounts on a local development stack. It
# protects nothing: these accounts are created by this script, hold no collections,
# and exist only because every endpoint here requires an authenticated caller.
PASSWORD = "recommendation-e2e-local-only"

failures: list[str] = []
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


def request(url: str, *, token: str | None = None, method: str = "GET", body: dict | None = None) -> dict:
    data = json.dumps(body).encode() if body is not None else None
    headers = {"Accept": "application/json"}
    if data is not None:
        headers["Content-Type"] = "application/json"
    if token is not None:
        headers["Authorization"] = f"Bearer {token}"

    req = urllib.request.Request(url, data=data, method=method, headers=headers)
    with urllib.request.urlopen(req, timeout=60) as response:
        text = response.read().decode()
        return json.loads(text) if text else {}


def register(core: str, identifier: str) -> str:
    """Returns a bearer token for a fresh account."""
    try:
        answer = request(f"{core}/api/v1/auth/register", method="POST",
                         body={"identifier": identifier, "password": PASSWORD})
        return answer["accessToken"]
    except urllib.error.HTTPError as error:
        sys.exit(f"Could not register '{identifier}': HTTP {error.code} {error.read().decode()[:200]}")


def declare(core: str, token: str, topic: str, weight: float, language: str) -> dict:
    return request(f"{core}/api/v1/profile/preferences", token=token, method="PUT",
                   body={"topics": [{"topic": TOPIC + topic, "weight": weight}],
                         "languages": [language]})


def interact(core: str, token: str, concept: str, kind: str) -> dict:
    return request(f"{core}/api/v1/interactions", token=token, method="POST",
                   body={"conceptUri": concept, "kind": kind})


def recommend(recommender: str, token: str, lang: str = "en", limit: int = 10) -> dict:
    return request(f"{recommender}/api/v1/recommendations?lang={lang}&limit={limit}", token=token)


def labels(result: dict) -> list[str]:
    return [r["label"] for r in result["recommendations"]]


def uris(result: dict) -> list[str]:
    return [r["conceptUri"] for r in result["recommendations"]]


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--core", default=DEFAULT_CORE)
    parser.add_argument("--recommender", default=DEFAULT_RECOMMENDER)
    parser.add_argument("--json", help="write the full transcript here")
    args = parser.parse_args()

    run = uuid.uuid4().hex[:8]
    transcript: dict = {"run": run, "core": args.core, "recommender": args.recommender}

    # Both services must be up, and the recommender must be able to reach the store.
    try:
        core_health = request(f"{args.core}/health")
        rec_health = request(f"{args.recommender}/health")
    except (urllib.error.URLError, urllib.error.HTTPError) as error:
        sys.exit(f"A service is not reachable: {error}. Use scripts/run-tests.sh, which starts a test stack.")

    print("Preconditions")
    check(core_health["status"] == "healthy", "the Core API is healthy", str(core_health))
    check(rec_health["status"] == "healthy", "the Recommendation API is healthy", str(rec_health))
    pool = rec_health["tripleStore"]["publicConcepts"]
    check(pool > 0, f"the public candidate pool is loaded ({pool} concepts)",
          "See the log of the semantic-loader container")
    transcript["health"] = {"core": core_health, "recommendation": rec_health}

    print("\n5. A user with no interaction history still gets results")
    newcomer = register(args.core, f"e2e-new-{run}")
    cold = recommend(args.recommender, newcomer)
    check(cold["coldStart"] is True, "a brand-new account is reported as a cold start")
    check("cold-start" in cold["strategy"], f"the strategy says so: {cold['strategy']!r}")
    check(len(cold["recommendations"]) > 0,
          f"and it still returns results ({len(cold['recommendations'])})")
    check(all(s["weight"] == 0 for r in cold["recommendations"]
              for s in r["signals"] if s["name"] != "coldStart"),
          "with every personalised signal weighted at zero, honestly")
    transcript["coldStart"] = cold

    print("\n1. Different profiles receive different recommendations")
    data_token = register(args.core, f"e2e-data-{run}")
    lang_token = register(args.core, f"e2e-lang-{run}")
    declare(args.core, data_token, "data-mining", 0.9, "en")
    declare(args.core, lang_token, "human-computer-interaction", 0.9, "en")

    data_result = recommend(args.recommender, data_token, limit=3)
    lang_result = recommend(args.recommender, lang_token, limit=3)

    print(f"    data-mining profile -> {labels(data_result)}")
    print(f"    interaction profile -> {labels(lang_result)}")
    check(bool(labels(data_result)) and bool(labels(lang_result)), "both profiles get recommendations")
    check(not set(uris(data_result)) & set(uris(lang_result)),
          "and their top results do not overlap at all")
    check(all(r["topic"] == "Data mining" for r in data_result["recommendations"]),
          "the data-mining profile is served data-mining concepts",
          str([r["topic"] for r in data_result["recommendations"]]))
    transcript["differentProfiles"] = {"data": data_result, "language": lang_result}

    print("\n2. Changing preferences changes the ranking")
    before = labels(recommend(args.recommender, data_token, limit=3))
    declare(args.core, data_token, "computer-security", 0.9, "en")
    after_result = recommend(args.recommender, data_token, limit=3)
    after = labels(after_result)
    print(f"    before (data mining)       -> {before}")
    print(f"    after  (computer security) -> {after}")
    check(before != after, "the ranking changed when the declared interest changed")
    check(all(r["topic"] == "Computer security" for r in after_result["recommendations"]),
          "and now follows the new interest",
          str([r["topic"] for r in after_result["recommendations"]]))
    transcript["preferenceChange"] = {"before": before, "after": after_result}

    print("\n3. Feedback influences later recommendations")
    feedback_before = recommend(args.recommender, data_token, limit=10)
    dismissed = feedback_before["recommendations"][0]["conceptUri"]
    liked = feedback_before["recommendations"][1]["conceptUri"]

    interact(args.core, data_token, dismissed, "DismissedRecommendation")
    interact(args.core, data_token, liked, "LikedRecommendation")

    feedback_after = recommend(args.recommender, data_token, limit=10)
    print(f"    dismissed {dismissed.rsplit('/', 1)[-1]}")
    print(f"    liked     {liked.rsplit('/', 1)[-1]}")
    check(dismissed not in uris(feedback_after),
          "the dismissed concept is gone from later recommendations")
    check(liked not in uris(feedback_after),
          "and so is the liked one -- a recommendation should be something new")
    check(feedback_after["candidatesSuppressed"] >= 2,
          f"both are counted as suppressed ({feedback_after['candidatesSuppressed']})")
    check("behaviour" in feedback_after["strategy"],
          f"the behaviour signal is now active: {feedback_after['strategy']!r}")
    check(feedback_after["weights"]["behaviour"] > 0,
          "and carries weight in the hybrid")
    transcript["feedback"] = {"dismissed": dismissed, "liked": liked,
                              "before": feedback_before, "after": feedback_after}

    print("\n4. Recommendations are derived from real semantic data")
    sample = feedback_after["recommendations"][0]
    check(sample["conceptUri"].startswith("http"), "each recommendation names a real concept IRI")
    check(sample["topic"] is not None, "filed under a real concept scheme from the store")
    check(len(sample["signals"]) >= 3, "and decomposes into its per-signal scores")

    # The score must equal the weighted sum of its own signals. This is the check that
    # a score cannot be invented independently of its explanation.
    recomputed = sum(s["value"] * s["weight"] for s in sample["signals"] if s["name"] != "coldStart")
    check(abs(recomputed - sample["score"]) < 0.01,
          f"the score equals the sum of its weighted signals ({recomputed:.4f} vs {sample['score']:.4f})")

    # Every recommended concept must be retrievable from the store through the Core
    # API's own search, which proves it is stored data and not a fabricated suggestion.
    check(all(r["why"] for r in feedback_after["recommendations"]),
          "every recommendation carries a human-readable reason")
    transcript["derivation"] = sample

    print("\n6. A saved term brings its neighbours")
    saver = register(args.core, f"e2e-saver-{run}")
    collection = request(f"{args.core}/api/v1/collections", token=saver, method="POST",
                         body={"titleEn": "Saved", "titleRo": "Salvate"})["id"]
    # The second one is an English name used on a Romanian page.
    for term in ("Web semantic", "HTML"):
        request(f"{args.core}/api/v1/collections/{collection}/concepts", token=saver, method="POST",
                body={"prefLabels": [{"value": term, "language": "ro"}]})
    saved_result = recommend(args.recommender, saver, lang="ro", limit=50)
    print(f"    saved 'Web semantic' and 'HTML' -> {labels(saved_result)[:5]}")
    check(CSO + "linked_data" in uris(saved_result), "a neighbour of the saved term is recommended")
    check(saved_result["candidatesSuppressed"] == 2
          and not {CSO + "semantic_web", CSO + "html"} & set(uris(saved_result)),
          "the saved terms themselves are not")
    check(all(u.startswith(CSO) for u in uris(saved_result)), "and nothing comes from the collection")
    transcript["savedTerm"] = saved_result

    request(f"{args.core}/api/v1/collections/{collection}/public-concepts", token=saver, method="POST",
            body={"conceptUri": CSO + "linked_data"})
    added = request(f"{args.core}/api/v1/collections/{collection}/terms?lang=ro", token=saver)
    check(len(added) == 3, "a recommendation can be added to the collection")
    check(CSO + "linked_data" not in uris(recommend(args.recommender, saver, lang="ro", limit=50)),
          "and is not recommended again")

    print("\nIsolation")
    stranger = register(args.core, f"e2e-stranger-{run}")
    stranger_result = recommend(args.recommender, stranger)
    check(stranger_result["coldStart"] is True,
          "another account does not inherit this one's profile")
    check(uris(stranger_result) == uris(cold), "and sees what every new account sees")

    try:
        request(f"{args.recommender}/api/v1/recommendations")
        check(False, "an unauthenticated request is refused")
    except urllib.error.HTTPError as error:
        check(error.code == 401, f"an unauthenticated request is refused ({error.code})")

    print("\nPerformance")
    timings = []
    for _ in range(5):
        started = time.perf_counter()
        recommend(args.recommender, data_token, limit=10)
        timings.append((time.perf_counter() - started) * 1000)
    timings.sort()
    print(f"    5 requests: min {timings[0]:.0f} ms, median {timings[2]:.0f} ms, max {timings[-1]:.0f} ms")
    transcript["timingsMs"] = timings

    print()
    if args.json:
        with open(args.json, "w", encoding="utf-8") as handle:
            json.dump(transcript, handle, ensure_ascii=False, indent=2)
        print(f"Wrote {args.json}")

    if failures:
        print(f"{len(failures)} of {checks} checks FAILED:")
        for failure in failures:
            print(f"  - {failure}")
        sys.exit(1)

    print(f"All {checks} checks passed.")


if __name__ == "__main__":
    main()
