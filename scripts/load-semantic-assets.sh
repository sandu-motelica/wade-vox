#!/usr/bin/env bash
# Loads the VoX ontology and the demo seed data into the running Fuseki instance.
#
# Everything goes into NAMED graphs. The dataset is configured with
# tdb2:unionDefaultGraph, which makes the queryable default graph the union of the
# named graphs; triples written to the real default graph are then invisible to
# queries. That bit the P1 spike once, so it is written down here rather than
# rediscovered.
#
# Usage: scripts/load-semantic-assets.sh [fuseki-base-url]
#        default base URL: http://127.0.0.1:3030/vox

set -euo pipefail

BASE_URL="${1:-http://127.0.0.1:3030/vox}"
REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

ONTOLOGY_GRAPH="https://example.org/vox/graph/ontology"
SEED_GRAPH="https://example.org/vox/graph/collection/web-knowledge"
# The shared candidate pool the recommender draws from. Its own graph, because it
# belongs to no user: every reader's scope includes it and no writer's scope does.
PUBLIC_GRAPH="https://example.org/vox/graph/public/taxonomy"

urlencode() {
  printf %s "$1" | sed 's/:/%3A/g; s#/#%2F#g'
}

load() {
  local file="$1" graph="$2" label="$3"
  local status
  status=$(curl -sS -m 60 -o /dev/null -w '%{http_code}' \
    -X PUT -H 'Content-Type: text/turtle' \
    --data-binary "@${file}" \
    "${BASE_URL}/data?graph=$(urlencode "$graph")")

  # PUT replaces the graph, so re-running this script is idempotent.
  if [[ "$status" != "200" && "$status" != "201" && "$status" != "204" ]]; then
    echo "FAILED to load ${label}: HTTP ${status}" >&2
    exit 1
  fi
  echo "loaded ${label} -> ${graph} (HTTP ${status})"
}

echo "Waiting for Fuseki at ${BASE_URL} ..."
for _ in $(seq 1 30); do
  if curl -sS -m 5 -o /dev/null "${BASE_URL%/vox}/\$/ping" 2>/dev/null; then break; fi
  sleep 2
done

load "${REPO_ROOT}/semantic/ontology/vox.ttl"        "${ONTOLOGY_GRAPH}" "ontology"
load "${REPO_ROOT}/semantic/seed/demo-collection.ttl" "${SEED_GRAPH}"     "demo seed"
load "${REPO_ROOT}/semantic/seed/public-taxonomy.ttl" "${PUBLIC_GRAPH}"   "public taxonomy"

echo
echo "Triples now in the store, by graph:"
curl -sS -m 20 -H 'Accept: text/csv' --get "${BASE_URL}/query" \
  --data-urlencode 'query=SELECT ?g (COUNT(*) AS ?triples) WHERE { GRAPH ?g { ?s ?p ?o } } GROUP BY ?g ORDER BY ?g'
