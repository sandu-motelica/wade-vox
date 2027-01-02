"""The production configuration must close what it claims to close.

Written after the overlay shipped claiming the triple store was unreachable from the host
while it was still published: `ports: []` looked like it removed the development mapping,
but Compose merges lists, so it was a no-op. So the merged configuration is rendered and
inspected here rather than reasoned about.

It also checks that every address follows VOX_DOMAIN, and that `.env.example` names exactly
the variables that the Compose files read.

Run from the repository root; needs `docker compose` on PATH. It never reads `.env`.
"""

from __future__ import annotations

import os
import re
import subprocess
import sys
import tempfile
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[2]
FILES = ("docker-compose.yml", "docker-compose.prod.yml")
DOMAIN = "vox.test"
SETTINGS = {"VOX_DOMAIN": DOMAIN, "VOX_AUTH_SIGNING_KEY": "not-a-secret"}

failures: list[str] = []
checks = 0


def check(condition: bool, description: str, detail: object = "") -> None:
    global checks
    checks += 1
    print(f"  {'ok  ' if condition else 'FAIL'} {description}")
    if not condition:
        failures.append(f"{description} -- {detail}" if detail else description)


def compose_config(settings: dict[str, str], *files: str) -> subprocess.CompletedProcess:
    """Renders the files with these settings only, whatever is in .env or in the shell."""
    environment = {name: value for name, value in os.environ.items()
                   if not name.startswith(("VOX_", "COMPOSE_"))}
    with tempfile.TemporaryDirectory() as folder:
        env_file = Path(folder) / "settings"
        env_file.write_text("".join(f"{name}={value}\n" for name, value in settings.items()))
        arguments = ["docker", "compose", "--env-file", str(env_file)]
        for name in files:
            arguments += ["-f", name]
        return subprocess.run(arguments + ["config"], cwd=ROOT, env=environment,
                              capture_output=True, text=True, encoding="utf-8")


def services_of(*files: str) -> dict[str, dict]:
    result = compose_config(SETTINGS, *files)
    if result.returncode != 0:
        raise SystemExit(f"docker compose config failed:\n{result.stderr}")
    return yaml.safe_load(result.stdout)["services"]


def published(service: dict) -> list[str]:
    return [f"{port.get('host_ip', '*')}:{port['published']}" for port in service.get("ports") or []]


def main() -> int:
    print("\nDevelopment configuration")
    development = services_of(FILES[0])
    ports = [port for service in development.values() for port in published(service)]
    check(bool(published(development["fuseki"])), "the triple store can be inspected from the host")
    check(all(port.startswith("127.0.0.1:") for port in ports), "every port is on loopback only", ports)

    print("\nPublic ports in production")
    services = services_of(*FILES)
    for name, service in sorted(services.items()):
        expected = ["*:80", "*:443"] if name == "web" else []
        check(published(service) == expected,
              f"{name} publishes {'only 80 and 443' if expected else 'nothing'}", published(service))

    def networks(name: str) -> set[str]:
        return set(services[name]["networks"])

    check(not networks("web") & (networks("fuseki") | networks("nlp")),
          "the public proxy shares no network with the triple store or the NLP service")

    print("\nAddresses and keys in production")
    core = services["core-api"]["environment"]
    recommender = services["recommendation-api"]["environment"]
    base = f"https://{DOMAIN}/"
    check([core["Vox__BaseUri"], recommender["Recommendation__BaseUri"],
           services["semantic-loader"]["environment"]["VOX_BASE_URI"]] == [base] * 3,
          "both APIs and the loader use the address derived from VOX_DOMAIN")
    check(recommender["Recommendation__AllowedOrigins"] == f"https://{DOMAIN}",
          "the recommendation service accepts the dashboard's origin only")
    check(core["Vox__TrustedProxy"] == services["web"]["networks"]["vox-edge"]["ipv4_address"],
          "the Core API trusts the fixed address of the proxy and no other")
    for name, environment in (("core-api", core), ("recommendation-api", recommender)):
        check(environment["ASPNETCORE_ENVIRONMENT"] == "Production", f"{name} runs as Production")
    check(core["Vox__Auth__SigningKey"] == recommender["Recommendation__Auth__SigningKey"],
          "both APIs are given the same signing key")
    for name in SETTINGS:
        others = {key: value for key, value in SETTINGS.items() if key != name}
        result = compose_config(others, *FILES)
        check(result.returncode != 0 and name in result.stderr, f"it does not start without {name}")

    print("\nPrivileges and logs in production")
    for name, service in sorted(services.items()):
        check("no-new-privileges:true" in (service.get("security_opt") or []),
              f"{name} cannot gain privileges")
        check("max-size" in ((service.get("logging") or {}).get("options") or {}),
              f"{name} caps its log size")

    print("\nFiles in the repository")
    text = {name: (ROOT / name).read_text(encoding="utf-8") for name in (*FILES, ".env.example")}
    literal = [line.strip() for name in FILES for line in text[name].splitlines()
               if "SigningKey" in line and "${" not in line]
    check(not literal, "no Compose file holds a literal signing key", literal)
    read = {name for file in FILES for name in re.findall(r"\$\{(\w+)", text[file])} | {"COMPOSE_FILE"}
    offered = set(re.findall(r"^#?([A-Z][A-Z0-9_]+)=", text[".env.example"], re.MULTILINE))
    check(read == offered, "every variable in .env.example is read by Compose, and the reverse",
          sorted(read ^ offered))

    print(f"\n{checks - len(failures)}/{checks} checks passed")
    if failures:
        print("\nFailures:")
        for failure in failures:
            print(f"  - {failure}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
