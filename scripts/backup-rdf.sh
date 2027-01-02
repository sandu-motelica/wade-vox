#!/usr/bin/env bash
# Backs up the whole triple store to one compressed N-Quads file.
#
# N-Quads rather than a copy of the TDB2 directory: every line names its graph, so the
# named graphs that carry the authorization boundary survive the round trip, and the
# file does not depend on the on-disk layout, so it still restores after a Fuseki
# upgrade. Accounts are in the store too, password hashes included: keep the file private.
#
# Usage: scripts/backup-rdf.sh [destination-directory]     default: backups/
# Needs the Compose stack running. It talks to Fuseki from inside its container, so it
# works the same whether or not the store has a port on the host.

set -euo pipefail

# In a subshell, so that file arguments stay relative to where the script was called.
compose() { (cd "$(dirname "${BASH_SOURCE[0]}")/.." && docker compose "$@"); }

DESTINATION="${1:-backups}"
FILE="${DESTINATION}/vox-$(date -u +%Y%m%dT%H%M%SZ).nq.gz"

umask 077
mkdir -p "${DESTINATION}"

# Written under another name first, so an interrupted backup never looks like a good one.
trap 'rm -f "${FILE}.part"' EXIT
compose exec -T fuseki \
  curl -fsS -H 'Accept: application/n-quads' http://localhost:3030/vox/data | gzip > "${FILE}.part"

QUADS="$(gunzip -c "${FILE}.part" | wc -l | tr -d ' ')"
if [[ "${QUADS}" -eq 0 ]]; then
  echo "Refusing to keep an empty backup: the store returned no statements." >&2
  exit 1
fi

mv "${FILE}.part" "${FILE}"
echo "${FILE}: ${QUADS} statements"
