#!/usr/bin/env bash
# Restores the triple store from a file written by scripts/backup-rdf.sh.
#
# DESTRUCTIVE: replaces every graph in the store, so it refuses to run without --force.
#
# Usage: scripts/restore-rdf.sh <backup.nq.gz> --force
# Needs the Compose stack running, with the same VOX_DOMAIN the backup was made under.

set -euo pipefail

# In a subshell, so that file arguments stay relative to where the script was called.
compose() { (cd "$(dirname "${BASH_SOURCE[0]}")/.." && docker compose "$@"); }

FILE="${1:-}"
if [[ ! -f "${FILE}" || "${2:-}" != "--force" ]]; then
  echo "Usage: scripts/restore-rdf.sh <backup.nq.gz> --force" >&2
  echo "It replaces everything in the store with the content of the file." >&2
  exit 2
fi

# The whole file is read before anything is replaced: a damaged one stops here.
QUADS="$(gunzip -c "${FILE}" | wc -l | tr -d ' ')"
if [[ "${QUADS}" -eq 0 ]]; then
  echo "Refusing to restore from an empty file: ${FILE}" >&2
  exit 1
fi

echo "Restoring ${QUADS} statements ..."
# Nothing else may write meanwhile, and the background reasoning writes on its own.
compose stop core-api
trap 'compose start core-api' EXIT

# PUT, not POST: PUT replaces, POST merges, and a merge would keep whatever a bad write
# had left behind.
gunzip -c "${FILE}" | compose exec -T fuseki \
  curl -fsS -o /dev/null -X PUT -H 'Content-Type: application/n-quads' \
  --data-binary @- http://localhost:3030/vox/data

AFTER="$(compose exec -T fuseki curl -fsS -H 'Accept: text/csv' \
  --data-urlencode 'query=SELECT (COUNT(*) AS ?n) WHERE { GRAPH ?g { ?s ?p ?o } }' \
  http://localhost:3030/vox/query | tail -1 | tr -d '\r')"
echo "Restored. Statements in the store: ${AFTER}"
[[ "${AFTER}" -eq "${QUADS}" ]] || { echo "Expected ${QUADS}." >&2; exit 1; }
