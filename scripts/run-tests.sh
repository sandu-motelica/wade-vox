#!/usr/bin/env bash
# Runs the tests that need a running stack on a throwaway one, so they never touch the
# development data. The stack and its store are removed at the end, even after a failure.
#
# Usage: scripts/run-tests.sh              every suite below
#        scripts/run-tests.sh <command>    one command, for example
#                                          python tests/integration/performance.py

set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

stack() { docker compose -f docker-compose.yml -f docker-compose.test.yml "$@"; }
cleanup() {
  stack --profile tests down --volumes --remove-orphans
  docker image rm -f vox-test-{fuseki,core-api,recommendation-api,nlp} >/dev/null 2>&1 || true
}
trap cleanup EXIT

# The scripts need a few packages; they stay in the ignored .venv-tools.
[[ -d .venv-tools ]] || python -m venv .venv-tools
export PATH="$PWD/.venv-tools/Scripts:$PWD/.venv-tools/bin:$PATH" PYTHONUTF8=1
python -m pip install -q pyshacl==0.40.2 pyyaml html5lib pyRdfa3

cleanup   # a run that was killed may have left its store behind
stack up -d --build --wait
bash scripts/load-semantic-assets.sh http://127.0.0.1:3031/vox

if [[ $# -gt 0 ]]; then
  "$@"
  exit
fi

failed=()
run() { echo; echo "=== $*"; "$@" || failed+=("$*"); }

run stack run --rm dotnet-tests
run python tests/integration/check_routes.py
run python tests/integration/e2e_journeys.py
run python tests/integration/recommendation_e2e.py
run python tests/integration/validate_linked_data.py
run python tests/integration/security_probes.py

echo
if [[ ${#failed[@]} -gt 0 ]]; then
  printf 'FAILED: %s\n' "${failed[@]}"
  exit 1
fi
echo "All suites passed."
