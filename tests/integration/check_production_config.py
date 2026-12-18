"""The production overlay must actually close what it claims to close.

Written after the overlay shipped claiming the triple store was unreachable from the
host while it was still published on 127.0.0.1:3030. `ports: []` looked like it removed
the development mapping; Compose merges sequences, so it was a no-op. The claim was in
a comment, the reality was in the merge semantics, and nothing compared the two.

So the merged configuration is rendered and inspected here rather than reasoned about.
Run from the repository root; needs `docker compose` on PATH.
"""

from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[2]

# The two services the browser talks to directly. Everything else is internal, and the
# whole point of the overlay is that internal means unreachable.
PUBLIC = {"core-api", "recommendation-api"}

failures: list[str] = []
checks = 0


def check(condition: bool, description: str, detail: str = "") -> None:
    global checks
    checks += 1
    if condition:
        print(f"  ok   {description}")
    else:
        failures.append(description + (f" -- {detail}" if detail else ""))
        print(f"  FAIL {description}" + (f" -- {detail}" if detail else ""))


def rendered(*files: str) -> dict:
    arguments = ["docker", "compose"]
    for name in files:
        arguments += ["-f", name]
    arguments.append("config")

    result = subprocess.run(
        arguments, cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    if result.returncode != 0:
        raise SystemExit(f"docker compose config failed:\n{result.stderr}")
    return yaml.safe_load(result.stdout)


def published(service: dict) -> list[str]:
    return [
        f"{port.get('host_ip', '*')}:{port.get('published')}"
        for port in (service.get("ports") or [])
    ]


def main() -> int:
    print("\nDevelopment configuration")
    development = rendered("docker-compose.yml")

    check("fuseki" in development["services"], "the base file defines the triple store")
    check(bool(published(development["services"]["fuseki"])),
          "the triple store is published in development, so a reviewer can query it")

    print("\nProduction overlay")
    production = rendered("docker-compose.yml", "docker-compose.prod.yml")
    services = production["services"]

    for name, service in sorted(services.items()):
        ports = published(service)
        if name in PUBLIC:
            check(bool(ports), f"{name} is still reachable", f"ports: {ports}")
        else:
            check(not ports,
                  f"{name} is not reachable from the host",
                  f"still published on {ports}")

    # The update endpoint is the entire write boundary. Anything that can reach it can
    # rewrite any user's vocabulary without passing through the Core API's authorization.
    fuseki = services.get("fuseki", {})
    check(not published(fuseki),
          "the triple store's update endpoint is off the host network")

    print("\nProduction environment")
    for name in sorted(PUBLIC & set(services)):
        environment = services[name].get("environment") or {}
        if isinstance(environment, list):
            environment = dict(
                item.split("=", 1) for item in environment if "=" in item)

        check(environment.get("ASPNETCORE_ENVIRONMENT") == "Production",
              f"{name} runs as Production",
              f"got {environment.get('ASPNETCORE_ENVIRONMENT')!r}")

        # Production is what makes the configuration guards bite: outside Development
        # the API refuses a placeholder signing key and a documentation base URI.
        check("Vox__Auth__SigningKey" in environment,
              f"{name} is given a signing key")

    print("\nSecrets and logging")
    for name, service in sorted(services.items()):
        options = service.get("security_opt") or []
        check("no-new-privileges:true" in options,
              f"{name} cannot gain privileges")

        logging = service.get("logging") or {}
        size = (logging.get("options") or {}).get("max-size")
        check(size is not None, f"{name} caps its log size", f"logging: {logging}")

    # Nothing in either compose file may carry a literal secret: they are committed.
    for name in ("docker-compose.yml", "docker-compose.prod.yml"):
        text = (ROOT / name).read_text(encoding="utf-8")
        suspicious = [
            line.strip() for line in text.splitlines()
            if "SigningKey" in line and "${" not in line
        ]
        check(not suspicious, f"{name} holds no literal signing key", json.dumps(suspicious))

    print(f"\n{checks - len(failures)}/{checks} checks passed")
    if failures:
        print("\nFailures:")
        for failure in failures:
            print(f"  - {failure}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
