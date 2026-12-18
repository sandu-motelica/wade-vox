"""Latency and concurrent-load measurement against the running VoX stack.

What this is and is not. It is a repeatable measurement of the deployed stack on one
developer machine, taken through the same HTTP surface a client uses, so the numbers
include serialization, authorization and the triple store. It is not a benchmark: one
machine, one process per service, a warm cache and a dataset of a few thousand triples
do not predict behaviour under real load, and nothing here should be quoted as
throughput. The point is to find out which operations are expensive, whether any of
them fall over when called concurrently, and whether the store stays correct while
they do.

Measured:

  1. Read latency per endpoint, as a distribution rather than a mean.
  2. Reasoning cost against hierarchy size, which is the one operation whose cost grows
     with the data.
  3. Concurrent reads by many users at once.
  4. Concurrent writes to one collection, checked afterwards for lost updates.
  5. Concurrent refreshes of the same collection, which is the one race that could
     corrupt the inference markings.

Usage:
    python tests/integration/performance.py
    python tests/integration/performance.py --users 20 --requests 20 --json perf.json
"""
from __future__ import annotations

import argparse
import concurrent.futures
import json
import statistics
import sys
import time
import urllib.error
import urllib.request
import uuid

DEFAULT_CORE = "http://127.0.0.1:8081"
DEFAULT_RECOMMENDER = "http://127.0.0.1:8082"
ID = "https://example.org/vox/id/"
PASSWORD = "performance-local-only"

results: dict[str, object] = {}
problems: list[str] = []


def call(url: str, *, token: str | None = None, method: str = "GET",
         body: dict | None = None, accept: str = "application/json") -> tuple[int, str, float]:
    """Returns (status, body, elapsed-milliseconds)."""
    data = json.dumps(body).encode() if body is not None else None
    headers = {"Accept": accept}
    if data is not None:
        headers["Content-Type"] = "application/json"
    if token is not None:
        headers["Authorization"] = f"Bearer {token}"

    request = urllib.request.Request(url, data=data, method=method, headers=headers)
    started = time.perf_counter()
    try:
        with urllib.request.urlopen(request, timeout=120) as response:
            text = response.read().decode("utf-8", "replace")
            return response.status, text, (time.perf_counter() - started) * 1000
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode("utf-8", "replace"), (time.perf_counter() - started) * 1000
    except urllib.error.URLError as error:
        return 0, str(error), (time.perf_counter() - started) * 1000


def ok(url: str, **kw) -> dict:
    status, text, _ = call(url, **kw)
    if not 200 <= status < 300:
        sys.exit(f"Unexpected HTTP {status} from {url}\n{text[:300]}")
    return json.loads(text) if text else {}


def account(core: str, prefix: str) -> str:
    identifier = f"{prefix}-{uuid.uuid4().hex[:10]}"
    return ok(f"{core}/api/v1/auth/register", method="POST",
              body={"identifier": identifier, "password": PASSWORD})["accessToken"]


def summarize(name: str, samples: list[float], errors: int = 0) -> dict:
    """A distribution, not a mean: a mean hides the tail that users actually feel."""
    ordered = sorted(samples)
    summary = {
        "samples": len(ordered),
        "errors": errors,
        "min_ms": round(ordered[0], 1) if ordered else None,
        "median_ms": round(statistics.median(ordered), 1) if ordered else None,
        "p95_ms": round(ordered[min(int(len(ordered) * 0.95), len(ordered) - 1)], 1) if ordered else None,
        "max_ms": round(ordered[-1], 1) if ordered else None,
    }
    print(f"  {name:46} n={summary['samples']:4}  "
          f"median {str(summary['median_ms']):>7}ms  p95 {str(summary['p95_ms']):>7}ms  "
          f"max {str(summary['max_ms']):>7}ms"
          + (f"  ERRORS {errors}" if errors else ""))
    if errors:
        problems.append(f"{name}: {errors} error(s)")
    return summary


# ---------------------------------------------------------------------------

def measure_read_latency(core: str, recommender: str, repeats: int) -> None:
    print(f"\n1. Read latency, {repeats} sequential calls each")

    token = account(core, "perf-read")
    cid = ok(f"{core}/api/v1/collections", token=token, method="POST",
             body={"titleEn": "Latency", "titleRo": "Latenta"})["id"]

    root = ok(f"{core}/api/v1/collections/{cid}/concepts", token=token, method="POST",
              body={"prefLabels": [{"value": "Database", "language": "en"},
                                   {"value": "Baza de date", "language": "ro"}]})["id"]
    for index in range(12):
        ok(f"{core}/api/v1/collections/{cid}/concepts", token=token, method="POST",
           body={"prefLabels": [{"value": f"Child {index}", "language": "en"}],
                 "broaderConceptUris": [ID + root]})
    ok(f"{core}/api/v1/collections/{cid}/inferences", token=token, method="POST")
    ok(f"{core}/api/v1/collections/{cid}/visibility", token=token, method="PUT",
       body={"visibility": "public"})

    endpoints = [
        ("health", f"{core}/health", None, "application/json"),
        ("list collections", f"{core}/api/v1/collections", token, "application/json"),
        ("list terms (13 concepts)", f"{core}/api/v1/collections/{cid}/terms?lang=en",
         token, "application/json"),
        ("search terms", f"{core}/api/v1/collections/{cid}/terms?lang=en&q=child",
         token, "application/json"),
        ("topic catalogue", f"{core}/api/v1/topics?lang=en", token, "application/json"),
        ("knowledge graph", f"{core}/api/v1/collections/{cid}/graph?concept={ID + root}&lang=en",
         token, "application/json"),
        ("inference status", f"{core}/api/v1/collections/{cid}/inferences", token,
         "application/json"),
        ("export turtle", f"{core}/api/v1/collections/{cid}/export?format=turtle",
         token, "text/turtle"),
        ("public page (HTML)", f"{core}/id/{root}", None, "text/html"),
        ("public page (Turtle)", f"{core}/id/{root}", None, "text/turtle"),
        ("public collection page", f"{core}/id/{cid}", None, "text/html"),
        ("recommendations", f"{recommender}/api/v1/recommendations?lang=en&limit=10",
         token, "application/json"),
    ]

    latency = {}
    for name, url, auth, accept in endpoints:
        # One warm-up call, excluded: the first request to an endpoint pays for JIT and
        # a cold query plan, which is a real cost but not the one a user meets.
        call(url, token=auth, accept=accept)

        samples, errors = [], 0
        for _ in range(repeats):
            status, _, elapsed = call(url, token=auth, accept=accept)
            if 200 <= status < 300:
                samples.append(elapsed)
            else:
                errors += 1
        latency[name] = summarize(name, samples, errors)

    results["read_latency"] = latency


def measure_reasoning_cost(core: str) -> None:
    print("\n2. Reasoning cost against hierarchy size")

    token = account(core, "perf-reason")
    sizes = [5, 10, 20, 40]
    measurements = {}

    for size in sizes:
        cid = ok(f"{core}/api/v1/collections", token=token, method="POST",
                 body={"titleEn": f"Chain of {size}", "titleRo": f"Lant de {size}"})["id"]

        # A chain, not a star: a chain of n concepts has O(n^2) transitive edges, which
        # is the worst case the transitive rule has to close over and therefore the
        # shape that shows the cost growing.
        previous = None
        for index in range(size):
            body = {"prefLabels": [{"value": f"Level {index}", "language": "en"}]}
            if previous:
                body["broaderConceptUris"] = [ID + previous]
            previous = ok(f"{core}/api/v1/collections/{cid}/concepts", token=token,
                          method="POST", body=body)["id"]

        report = ok(f"{core}/api/v1/collections/{cid}/inferences", token=token, method="POST")
        status = ok(f"{core}/api/v1/collections/{cid}/inferences", token=token)

        measurements[size] = {
            "concepts": size,
            "derived": report["triplesAdded"],
            "rounds": report["rounds"],
            "server_ms": report["elapsedMilliseconds"],
        }
        print(f"  chain of {size:3} concepts -> {report['triplesAdded']:5} derived triples, "
              f"{report['rounds']} round(s), {report['elapsedMilliseconds']:5} ms server-side"
              f"   (pending after: {status['pendingTotal']})")

        if status["pendingTotal"] != 0:
            problems.append(f"reasoning on a chain of {size} did not reach a fixed point")

    results["reasoning_cost"] = measurements


def measure_concurrent_reads(core: str, users: int, requests_each: int) -> None:
    print(f"\n3. {users} users reading concurrently, {requests_each} requests each")

    tokens = [account(core, f"perf-c{index}") for index in range(users)]
    collections = []
    for token in tokens:
        cid = ok(f"{core}/api/v1/collections", token=token, method="POST",
                 body={"titleEn": "Concurrent", "titleRo": "Concurent"})["id"]
        ok(f"{core}/api/v1/collections/{cid}/concepts", token=token, method="POST",
           body={"prefLabels": [{"value": "Concept", "language": "en"}]})
        collections.append(cid)

    def work(index: int) -> tuple[list[float], int, bool]:
        token, cid = tokens[index], collections[index]
        samples, errors = [], 0
        leaked = False
        for _ in range(requests_each):
            status, body, elapsed = call(
                f"{core}/api/v1/collections/{cid}/terms?lang=en", token=token)
            if 200 <= status < 300:
                samples.append(elapsed)
                # Under concurrency the real risk is not slowness but a response built
                # from another request's scope. Each user owns exactly one collection,
                # so anything else appearing here is a leak.
                if any(other in body for other in collections if other != cid):
                    leaked = True
            else:
                errors += 1
        return samples, errors, leaked

    started = time.perf_counter()
    with concurrent.futures.ThreadPoolExecutor(max_workers=users) as pool:
        outcomes = list(pool.map(work, range(users)))
    elapsed = time.perf_counter() - started

    samples = [sample for group, _, _ in outcomes for sample in group]
    errors = sum(error for _, error, _ in outcomes)
    leaks = sum(1 for _, _, leaked in outcomes if leaked)

    total = users * requests_each
    print(f"  {total} requests in {elapsed:.2f}s "
          f"({total / elapsed:.0f} requests/second observed)")
    results["concurrent_reads"] = summarize("concurrent read", samples, errors) | {
        "users": users, "wall_seconds": round(elapsed, 2),
        "observed_rps": round(total / elapsed, 1), "cross_user_leaks": leaks,
    }

    if leaks:
        problems.append(f"{leaks} user(s) saw another user's collection under concurrency")
    else:
        print(f"  no cross-user leakage: every response held only the caller's own collection")


def measure_concurrent_writes(core: str, writers: int, each: int) -> None:
    print(f"\n4. {writers} concurrent writers adding {each} concepts each to one collection")

    token = account(core, "perf-write")
    cid = ok(f"{core}/api/v1/collections", token=token, method="POST",
             body={"titleEn": "Contended", "titleRo": "Disputat"})["id"]

    def write(writer: int) -> tuple[list[float], int]:
        samples, errors = [], 0
        for index in range(each):
            status, _, elapsed = call(
                f"{core}/api/v1/collections/{cid}/concepts", token=token, method="POST",
                body={"prefLabels": [{"value": f"W{writer}-{index}", "language": "en"}]})
            if 200 <= status < 300:
                samples.append(elapsed)
            else:
                errors += 1
        return samples, errors

    started = time.perf_counter()
    with concurrent.futures.ThreadPoolExecutor(max_workers=writers) as pool:
        outcomes = list(pool.map(write, range(writers)))
    elapsed = time.perf_counter() - started

    samples = [sample for group, _ in outcomes for sample in group]
    errors = sum(error for _, error in outcomes)

    stored = ok(f"{core}/api/v1/collections/{cid}/terms?lang=en", token=token)
    expected = writers * each

    print(f"  {expected} writes in {elapsed:.2f}s; {len(stored)} concepts in the collection")
    results["concurrent_writes"] = summarize("concurrent write", samples, errors) | {
        "writers": writers, "expected": expected, "stored": len(stored),
        "wall_seconds": round(elapsed, 2),
    }

    # Every accepted write must be in the store. A lower count means a lost update:
    # two requests read-modify-wrote the same graph and one overwrote the other.
    if len(stored) != len(samples):
        problems.append(
            f"lost updates: {len(samples)} writes were accepted but {len(stored)} concepts "
            f"are stored")
    else:
        print(f"  no lost updates: every accepted write is in the store")


def measure_concurrent_reasoning(core: str, runners: int) -> None:
    print(f"\n5. {runners} concurrent refreshes of one collection")

    token = account(core, "perf-race")
    cid = ok(f"{core}/api/v1/collections", token=token, method="POST",
             body={"titleEn": "Reasoning race", "titleRo": "Cursa de rationament"})["id"]

    previous = None
    for index in range(12):
        body = {"prefLabels": [{"value": f"Node {index}", "language": "en"}]}
        if previous:
            body["broaderConceptUris"] = [ID + previous]
        previous = ok(f"{core}/api/v1/collections/{cid}/concepts", token=token,
                      method="POST", body=body)["id"]

    # The expected result, established by one uncontended run.
    baseline = ok(f"{core}/api/v1/collections/{cid}/inferences", token=token, method="POST")
    expected = baseline["triplesAdded"]
    print(f"  uncontended: {expected} derived triples")

    def refresh(_: int) -> tuple[int, float]:
        status, _, elapsed = call(f"{core}/api/v1/collections/{cid}/inferences",
                                  token=token, method="POST")
        return status, elapsed

    with concurrent.futures.ThreadPoolExecutor(max_workers=runners) as pool:
        outcomes = list(pool.map(refresh, range(runners)))

    errors = sum(1 for status, _ in outcomes if not 200 <= status < 300)
    samples = [elapsed for status, elapsed in outcomes if 200 <= status < 300]

    final = ok(f"{core}/api/v1/collections/{cid}/inferences", token=token)
    print(f"  after {runners} concurrent refreshes: {final['inferredTriples']} inferred "
          f"triples present, {final['pendingTotal']} pending")

    results["concurrent_reasoning"] = summarize("concurrent refresh", samples, errors) | {
        "runners": runners, "expected_triples": expected,
        "final_triples": final["inferredTriples"], "pending_after": final["pendingTotal"],
    }

    # A refresh retracts then re-derives. Run concurrently, one request can retract
    # what another has just written. The invariant that must survive is that the graph
    # ends in a consistent state: the right number of entailments and nothing pending.
    if final["pendingTotal"] != 0:
        problems.append(
            f"concurrent refreshes left {final['pendingTotal']} entailments underived: "
            f"retract-then-derive is not serialized, so two refreshes can interleave")
    elif final["inferredTriples"] != expected:
        problems.append(
            f"concurrent refreshes left {final['inferredTriples']} entailments where an "
            f"uncontended run produces {expected}")
    else:
        print("  the graph ended consistent: same entailment count, nothing pending")


# ---------------------------------------------------------------------------

def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--core", default=DEFAULT_CORE)
    parser.add_argument("--recommender", default=DEFAULT_RECOMMENDER)
    parser.add_argument("--repeats", type=int, default=15,
                        help="sequential calls per endpoint for the latency table")
    parser.add_argument("--users", type=int, default=12, help="concurrent readers")
    parser.add_argument("--requests", type=int, default=10, help="requests per reader")
    parser.add_argument("--writers", type=int, default=8, help="concurrent writers")
    parser.add_argument("--json", help="write the measurements here")
    args = parser.parse_args()

    core = args.core.rstrip("/")
    recommender = args.recommender.rstrip("/")

    print(f"Core API        {core}")
    print(f"Recommendation  {recommender}")
    print("One developer machine, one process per service. These are measurements of "
          "this stack,\nnot a benchmark: do not quote them as throughput.")

    started = time.monotonic()

    measure_read_latency(core, recommender, args.repeats)
    measure_reasoning_cost(core)
    measure_concurrent_reads(core, args.users, args.requests)
    measure_concurrent_writes(core, args.writers, 5)
    measure_concurrent_reasoning(core, 5)

    print(f"\n{'-' * 70}")
    print(f"Finished in {time.monotonic() - started:.1f}s")
    if problems:
        print(f"\n{len(problems)} correctness problem(s) observed under load:")
        for problem in problems:
            print(f"  - {problem}")
    else:
        print("No correctness problem observed under load.")

    if args.json:
        with open(args.json, "w", encoding="utf-8") as handle:
            json.dump({"results": results, "problems": problems}, handle, indent=2)

    # Slowness is a measurement, not a failure. A correctness problem under load is.
    sys.exit(1 if problems else 0)


if __name__ == "__main__":
    main()
