#!/usr/bin/env python3
"""Measures extraction quality against the hand-annotated fixtures.

Run with the stack up:

    python tests/integration/evaluate_extraction.py
    python tests/integration/evaluate_extraction.py --json results.json

Two things happen, in this order:

1. **The gold set is audited.** Every annotated term must occur literally in its
   fixture. This is what stops the annotation drifting into terms the page never
   used, which would make every number meaningless.
2. Each fixture is sent to the running extraction API and the returned terms are
   compared with the annotation.

Precision counts any annotated term -- `core` or `named_entities` -- as correct,
because returning a notable entity is not a mistake.

Recall is reported against `core` only. Named entities are reported as a separate
coverage figure: most occur once in the excerpt, and a frequency-weighted scorer
cannot rank a single mention near the top, so folding them into recall would measure
the scorer against a job it is not doing.
"""
from __future__ import annotations

import argparse
import json
import pathlib
import re
import sys
import time
import unicodedata
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURES = ROOT / "tests" / "fixtures" / "evaluation"
DEFAULT_API = "http://127.0.0.1:8081"
CUTOFFS = (10, 20)

# Romanian writes these two letters with a comma below, but a cedilla version is in
# wide use and both appear on real pages. Folding happens before every comparison.
CEDILLA = {"ş": "ș", "Ş": "Ș", "ţ": "ț", "Ţ": "Ț"}


def fold(value: str) -> str:
    """Lower-cases, removes diacritics and collapses whitespace and hyphens."""
    for source, target in CEDILLA.items():
        value = value.replace(source, target)
    value = unicodedata.normalize("NFD", value.lower())
    value = "".join(c for c in value if unicodedata.category(c) != "Mn")
    value = value.replace("-", " ").replace("’", "'")
    return re.sub(r"\s+", " ", value).strip()


def keys_for(entry: dict) -> set[str]:
    """Every accepted surface form of one gold term, folded."""
    return {fold(entry["term"])} | {fold(v) for v in entry.get("variants", [])}


def audit(gold: dict, text: str) -> list[str]:
    """Gold terms that do not occur in the fixture. Must be empty."""
    folded = fold(text)
    missing = []
    for tier in ("core", "named_entities"):
        for entry in gold[tier]:
            if not any(key in folded for key in keys_for(entry)):
                missing.append(f"{gold['fixture']}: '{entry['term']}' does not occur in the text")
    return missing


# The password for the harness's own throwaway account. It protects nothing: the
# account holds no collections and exists only because /api/v1/extract needs an
# authenticated caller since P3. It is not a credential for anything else, and the
# account is created on the local development stack.
HARNESS_IDENTIFIER = "evaluation-harness"
HARNESS_PASSWORD = "evaluation-harness-local-only"


def sign_in(api: str) -> str:
    """Returns a bearer token, registering the harness account if it is new."""
    body = json.dumps({
        "identifier": HARNESS_IDENTIFIER, "password": HARNESS_PASSWORD,
    }).encode()

    for path in ("/api/v1/auth/login", "/api/v1/auth/register"):
        request = urllib.request.Request(
            f"{api}{path}", data=body, method="POST",
            headers={"Content-Type": "application/json"})
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                return json.load(response)["accessToken"]
        except urllib.error.HTTPError as error:
            # 401 on login means the account does not exist yet, so try registering.
            # Any other status is a real failure and should not be retried.
            if error.code not in (401, 409):
                raise

    sys.exit("Could not sign in to the extraction API as the evaluation harness.")


def extract(api: str, token: str, html: str, url: str, language: str, limit: int) -> dict:
    body = json.dumps({
        "html": html, "url": url, "language": language,
        "limit": limit, "minScore": 0.0,
    }).encode()
    request = urllib.request.Request(
        f"{api}/api/v1/extract", data=body, method="POST",
        headers={"Content-Type": "application/json", "Authorization": f"Bearer {token}"})
    started = time.perf_counter()
    with urllib.request.urlopen(request, timeout=180) as response:
        payload = json.load(response)
    payload["_elapsedMs"] = (time.perf_counter() - started) * 1000
    return payload


def match(returned: list[str], entries: list[dict]) -> tuple[list[bool], set[int]]:
    """Which returned terms hit gold, and which gold entries were found.

    A returned term counts as a hit for a gold entry when their folded forms are
    equal. Substring matching is deliberately not used: it would let "data" claim
    "data model" and inflate every figure.
    """
    gold_keys = [keys_for(entry) for entry in entries]
    hits, found = [], set()
    for term in returned:
        folded = fold(term)
        index = next((i for i, keys in enumerate(gold_keys) if folded in keys), None)
        hits.append(index is not None)
        if index is not None:
            found.add(index)
    return hits, found


def run_audit() -> list[pathlib.Path]:
    """Checks the gold set against its fixtures. Needs no API, so CI can run it.

    Exits non-zero on the first inconsistency. A gold term that no longer occurs in
    its fixture silently lowers the recall denominator, which would make a quality
    regression look like an improvement.
    """
    gold_files = sorted(FIXTURES.glob("*.gold.json"))
    if not gold_files:
        sys.exit(f"No gold files in {FIXTURES}")

    problems: list[str] = []
    for path in gold_files:
        gold = json.loads(path.read_text(encoding="utf-8"))
        text = (FIXTURES / gold["fixture"]).read_text(encoding="utf-8")
        problems += audit(gold, text)

    if problems:
        print("The gold set does not match the fixtures:\n")
        for problem in problems:
            print("  -", problem)
        sys.exit(1)

    annotated = sum(
        len(json.loads(p.read_text(encoding="utf-8"))["core"])
        + len(json.loads(p.read_text(encoding="utf-8"))["named_entities"])
        for p in gold_files
    )
    print(f"Gold audit: all {annotated} annotated terms occur in their fixtures "
          f"({len(gold_files)} files).\n")
    return gold_files


def evaluate(api: str, limit: int) -> dict:
    gold_files = run_audit()
    token = sign_in(api)

    results = []
    for path in gold_files:
        gold = json.loads(path.read_text(encoding="utf-8"))
        html = (FIXTURES / gold["fixture"]).read_text(encoding="utf-8")
        try:
            payload = extract(api, token, html, gold["url"], gold["language"], limit)
        except urllib.error.URLError as error:
            sys.exit(f"Could not reach the extraction API at {api}: {error}")

        returned = [t["label"] for t in payload["terms"]]
        core_hits, core_found = match(returned, gold["core"])
        entity_hits, entity_found = match(returned, gold["named_entities"])

        # Precision counts a returned term as correct when it is *any* annotated
        # term. Returning "Amazon Alexa" is not an error just because entities are
        # scored separately for recall; counting it as one would penalise exactly the
        # behaviour the linking features need.
        good = [core or entity for core, entity in zip(core_hits, entity_hits)]

        entry = {
            "fixture": gold["fixture"],
            "language": gold["language"],
            "detected": payload["language"],
            "returned": len(returned),
            "coreTotal": len(gold["core"]),
            "namedTotal": len(gold["named_entities"]),
            "namedFound": len(entity_found),
            "elapsedMs": round(payload["_elapsedMs"]),
            "terms": returned,
            "missed": [gold["core"][i]["term"]
                       for i in range(len(gold["core"])) if i not in core_found],
            "spurious": [t for t, hit in zip(returned, good) if not hit][:12],
        }
        for k in CUTOFFS:
            top = good[:k]
            _, found_at_k = match(returned[:k], gold["core"])
            precision = sum(top) / len(top) if top else 0.0
            recall = len(found_at_k) / len(gold["core"]) if gold["core"] else 0.0
            f1 = 2 * precision * recall / (precision + recall) if precision + recall else 0.0
            entry[f"p@{k}"] = round(precision, 3)
            entry[f"r@{k}"] = round(recall, 3)
            entry[f"f1@{k}"] = round(f1, 3)
        entry["recallAll"] = round(len(core_found) / len(gold["core"]), 3) if gold["core"] else 0.0
        results.append(entry)

    return {"api": api, "limit": limit, "results": results, "summary": summarise(results)}


def summarise(results: list[dict]) -> dict:
    def mean(key: str, rows: list[dict]) -> float:
        return round(sum(r[key] for r in rows) / len(rows), 3) if rows else 0.0

    summary = {}
    for label, rows in (("all", results),
                        ("en", [r for r in results if r["language"] == "en"]),
                        ("ro", [r for r in results if r["language"] == "ro"])):
        if not rows:
            continue
        summary[label] = {key: mean(key, rows) for key in
                          [f"p@{k}" for k in CUTOFFS] + [f"r@{k}" for k in CUTOFFS]
                          + [f"f1@{k}" for k in CUTOFFS] + ["recallAll"]}
        summary[label]["namedCoverage"] = round(
            sum(r["namedFound"] for r in rows) / max(1, sum(r["namedTotal"] for r in rows)), 3)
    return summary


def report(data: dict) -> None:
    header = f"{'fixture':<16}{'lang':<6}{'P@10':>7}{'P@20':>7}{'R@20':>7}{'F1@20':>7}{'R(all)':>8}{'named':>8}{'ms':>7}"
    print(header)
    print("-" * len(header))
    for r in data["results"]:
        print(f"{r['fixture']:<16}{r['detected']:<6}{r['p@10']:>7.2f}{r['p@20']:>7.2f}"
              f"{r['r@20']:>7.2f}{r['f1@20']:>7.2f}{r['recallAll']:>8.2f}"
              f"{r['namedFound']:>4}/{r['namedTotal']:<3}{r['elapsedMs']:>7}")
    print()
    for label, s in data["summary"].items():
        print(f"  {label:<4} P@10={s['p@10']:.3f}  P@20={s['p@20']:.3f}  R@20={s['r@20']:.3f}  "
              f"F1@20={s['f1@20']:.3f}  R(all)={s['recallAll']:.3f}  named={s['namedCoverage']:.3f}")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--api", default=DEFAULT_API)
    parser.add_argument("--limit", type=int, default=40)
    parser.add_argument("--json", type=pathlib.Path, help="write the full result here")
    parser.add_argument("--detail", action="store_true", help="list missed and spurious terms")
    parser.add_argument("--audit-only", action="store_true",
                        help="check the gold set against its fixtures and stop; needs no API")
    args = parser.parse_args()

    if args.audit_only:
        run_audit()
        return

    data = evaluate(args.api, args.limit)
    report(data)

    if args.detail:
        for r in data["results"]:
            print(f"\n--- {r['fixture']}")
            print(f"  missed   : {', '.join(r['missed']) or 'none'}")
            print(f"  spurious : {', '.join(r['spurious']) or 'none'}")

    if args.json:
        args.json.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"\nWrote {args.json}")


if __name__ == "__main__":
    main()
