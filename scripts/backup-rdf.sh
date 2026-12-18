#!/usr/bin/env bash
# Backs up the whole triple store to one N-Quads file.
#
# N-Quads rather than a TDB2 directory copy, for three reasons that matter here:
# the graph name is part of every line, so the named graphs that carry the
# authorization boundary survive the round trip; the format is line-based, so a
# backup can be inspected, diffed and partially recovered with ordinary tools; and
# it does not depend on the TDB2 on-disk layout, so a backup taken today still
# restores after a Fuseki upgrade.
#
# Usage: scripts/backup-rdf.sh [destination-directory]
# Needs: a running Fuseki reachable at FUSEKI_HOST (default the compose port).

set -euo pipefail

FUSEKI_HOST="${FUSEKI_HOST:-http://127.0.0.1:${FUSEKI_HOST_PORT:-3030}}"
DESTINATION="${1:-backups}"
STAMP="$(date -u +%Y%m%dT%H%M%SZ)"
FILE="${DESTINATION}/vox-${STAMP}.nq"

mkdir -p "${DESTINATION}"

# The whole dataset, every graph, through the Graph Store protocol's default union.
# `?default` would return only the unnamed graph, which on this dataset is empty.
curl -fsS -H 'Accept: application/n-quads' \
     "${FUSEKI_HOST}/vox/data" \
     -o "${FILE}"

QUADS="$(wc -l < "${FILE}" | tr -d ' ')"
GRAPHS="$(awk '{ print $NF }' "${FILE}" | grep -c '^<' || true)"

# A backup whose size is never checked is a backup nobody knows is empty. Fuseki
# answers 200 with an empty body if the dataset does not exist, which is exactly the
# case a restore must not silently paper over.
if [ "${QUADS}" -eq 0 ]; then
  echo "Refusing to keep an empty backup: ${FUSEKI_HOST}/vox/data returned no quads." >&2
  rm -f "${FILE}"
  exit 1
fi

echo "${FILE}"
echo "  quads:  ${QUADS}"
echo "  graphs: $(awk '{ print $(NF-1) }' "${FILE}" | sort -u | wc -l | tr -d ' ')"
