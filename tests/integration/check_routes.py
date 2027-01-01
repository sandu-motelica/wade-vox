"""Checks that the running Core API routes every operation in contracts/openapi.yaml.

A 404 from this API can mean "no such route" or "no such resource". The script first
creates and publishes a real collection with one concept, so a 404 or a 405 on any
documented operation can only mean that nothing answers it. Any other status, such as
400 for the empty bodies sent here, means the operation is routed. A 500 fails the check
too: neither an empty body nor an unavailable external source should crash an endpoint.

    python tests/integration/check_routes.py [base-url]

Needs the running stack and PyYAML. It creates its own throwaway account.
"""

import json
import pathlib
import secrets
import sys
import urllib.error
import urllib.request

import yaml

BASE = (sys.argv[1] if len(sys.argv) > 1 else "http://127.0.0.1:8091").rstrip("/")
CONTRACT = pathlib.Path(__file__).resolve().parents[2] / "contracts" / "openapi.yaml"

# Reads first, then writes, and deletion last, so the resources outlive every probe.
METHODS = ["get", "post", "put", "patch", "delete"]


def send(method, path, body=None, token=None):
    request = urllib.request.Request(BASE + path, method=method.upper())
    if token:
        request.add_header("Authorization", f"Bearer {token}")
    if body is not None:
        request.add_header("Content-Type", "application/json")
        request.data = json.dumps(body).encode()
    try:
        with urllib.request.urlopen(request, timeout=90) as response:
            return response.status, response.read()
    except urllib.error.HTTPError as error:
        return error.code, error.read()


def create(method, path, body, token=None):
    status, payload = send(method, path, body, token)
    if status >= 300:
        sys.exit(f"Setup failed: {method} {path} -> {status} {payload[:300]!r}")
    return json.loads(payload)


def main():
    token = create("POST", "/api/v1/auth/register", {
        "identifier": f"routes-{secrets.token_hex(6)}",
        "password": secrets.token_urlsafe(24),
    })["accessToken"]
    collection = create("POST", "/api/v1/collections", {"titleEn": "Route check"}, token)["id"]
    concept = create("POST", f"/api/v1/collections/{collection}/concepts",
                     {"prefLabels": [{"value": "Route", "language": "en"}]}, token)["id"]
    create("PUT", f"/api/v1/collections/{collection}/visibility", {"visibility": "public"}, token)

    paths = yaml.safe_load(CONTRACT.read_text(encoding="utf-8"))["paths"]
    operations = sorted(
        ((method, path) for path, item in paths.items() for method in item if method in METHODS),
        # Deeper paths first, so that deleting the collection comes after what it holds.
        key=lambda operation: (METHODS.index(operation[0]), -operation[1].count("/")))

    failed = []
    for method, path in operations:
        url = (path.replace("{collectionId}", collection)
                   .replace("{conceptId}", concept)
                   .replace("/id/collection/{id}", f"/id/collection/{collection}")
                   .replace("/id/concept/{id}", f"/id/concept/{concept}")
                   .replace("{localName}", concept))
        if "{" in url:
            sys.exit(f"No value for a path parameter in {path}; add it to this script.")
        if url == "/api/v1/candidates":
            url += "?term=graph"

        status, _ = send(method, url, {} if method in ("post", "put", "patch") else None, token)
        print(f"  {method.upper():<6} {path} -> {status}")
        if status in (404, 405, 500):
            failed.append(f"{method.upper()} {path} -> {status}")

    if failed:
        print("\nNot routed (404, 405) or crashing (500):")
        for entry in failed:
            print(" -", entry)
        sys.exit(1)
    print(f"\nAll {len(operations)} documented operations are routed and none crashes.")


if __name__ == "__main__":
    main()
