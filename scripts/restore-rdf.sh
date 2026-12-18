#!/usr/bin/env bash
# Restores a triple store from an N-Quads backup.
#
# DESTRUCTIVE: replaces every graph in the target dataset. It refuses to run without
# --force, because the usual way to lose data to a restore script is to run it against
# the wrong dataset while meaning to inspect it.
#
# Usage: scripts/restore-rdf.sh <backup.nq> --force [--dataset vox]

set -euo pipefail

FILE="${1:-}"
shift || true

FORCE=0
DATASET="vox"
while [ $# -gt 0 ]; do
  case "$1" in
    --force)   FORCE=1 ;;
    --dataset) shift; DATASET="${1:-vox}" ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
  shift
done

FUSEKI_HOST="${FUSEKI_HOST:-http://127.0.0.1:${FUSEKI_HOST_PORT:-3030}}"

if [ -z "${FILE}" ] || [ ! -f "${FILE}" ]; then
  echo "Usage: scripts/restore-rdf.sh <backup.nq> --force [--dataset vox]" >&2
  exit 2
fi

if [ "${FORCE}" -ne 1 ]; then
  echo "This replaces every graph in ${FUSEKI_HOST}/${DATASET}. Re-run with --force." >&2
  exit 2
fi

QUADS="$(wc -l < "${FILE}" | tr -d ' ')"
if [ "${QUADS}" -eq 0 ]; then
  echo "Refusing to restore from an empty file: ${FILE}" >&2
  exit 1
fi

echo "Restoring ${QUADS} quads into ${FUSEKI_HOST}/${DATASET} ..."

# PUT, not POST: PUT replaces, POST merges. A restore that merged would leave
# whatever was already there, so a dataset restored after a bad write would still
# hold the bad write.
curl -fsS -X PUT \
     -H 'Content-Type: application/n-quads' \
     --data-binary "@${FILE}" \
     "${FUSEKI_HOST}/${DATASET}/data" > /dev/null

AFTER="$(curl -fsS "${FUSEKI_HOST}/${DATASET}/query" \
         --data-urlencode 'query=SELECT (COUNT(*) AS ?c) WHERE { GRAPH ?g { ?s ?p ?o } }' \
         -H 'Accept: text/csv' | tail -1 | tr -d '\r')"

echo "Restored. Quads in named graphs: ${AFTER}"
