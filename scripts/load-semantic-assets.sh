#!/usr/bin/env bash
# Loads the VoX ontology, the public taxonomy and the demo collection into Fuseki.
#
# Docker Compose runs it on every `up`, as the semantic-loader service. Each file replaces
# one named graph, so running it again is safe and never touches a user's data.
#
# Everything goes into NAMED graphs. The dataset is configured with
# tdb2:unionDefaultGraph, which makes the queryable default graph the union of the
# named graphs; triples written to the real default graph are then invisible to
# queries.
#
# Usage: scripts/load-semantic-assets.sh [fuseki-dataset-url]
#        default URL: http://127.0.0.1:3030/vox
#
#   VOX_BASE_URI  the address this deployment serves; default https://example.org/vox/
#   VOX_LOAD_DEMO false leaves the demo collection out; default true

set -euo pipefail

DATASET_URL="${1:-http://127.0.0.1:3030/vox}"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

# The files are written against this base and rewritten while they are loaded. The Core
# API does the same with the SHACL shapes (VoxVocabulary.FileBaseUri).
FILE_BASE="https://example.org/vox/"
BASE="${VOX_BASE_URI:-$FILE_BASE}"

urlencode() {
  printf %s "$1" | sed 's/:/%3A/g; s#/#%2F#g'
}

load() {
  local file="$1" graph="${BASE}graph/$2" label="$3"
  local status
  # PUT replaces the graph, so re-running this script is idempotent.
  status=$(sed "s|${FILE_BASE}|${BASE}|g" "${REPO_ROOT}/semantic/${file}" |
    curl -sS -m 60 -o /dev/null -w '%{http_code}' \
      -X PUT -H 'Content-Type: text/turtle' --data-binary @- \
      "${DATASET_URL}/data?graph=$(urlencode "$graph")")

  if [[ "$status" != "200" && "$status" != "201" && "$status" != "204" ]]; then
    echo "FAILED to load ${label}: HTTP ${status}" >&2
    exit 1
  fi
  echo "loaded ${label} -> ${graph} (HTTP ${status})"
}

echo "Waiting for Fuseki at ${DATASET_URL} ..."
for _ in $(seq 1 30); do
  if curl -sS -m 5 -o /dev/null "${DATASET_URL%/vox}/\$/ping" 2>/dev/null; then break; fi
  sleep 2
done

load ontology/vox.ttl ontology "ontology"
# The taxonomy every recommendation comes from. Its own graph, because it belongs to no
# user: every reader's scope includes it and no writer's scope does.
load seed/public-taxonomy.ttl public/taxonomy "public taxonomy"
# Belongs to no account, so no user sees it. The tests need it; a deployment does not.
if [[ "${VOX_LOAD_DEMO:-true}" == "true" ]]; then
  load seed/demo-collection.ttl collection/web-knowledge "demo collection"
fi
