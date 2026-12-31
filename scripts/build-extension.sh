#!/usr/bin/env bash
# Builds the unpacked Chrome extension into dist/extension/.
#
# Copies only the files the extension loads and checks that none is missing.
#
# Usage: build-extension.sh [--api-url=URL] [--dashboard-url=URL] [output-dir]
# The addresses can also be set as VOX_API_URL and VOX_DASHBOARD_URL; without either,
# the build keeps the development addresses in apps/extension/src/config.js.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
source_dir="$root/apps/extension"
output_dir="$root/dist/extension"
api_url="${VOX_API_URL:-}"
dashboard_url="${VOX_DASHBOARD_URL:-}"

for arg in "$@"; do
  case "$arg" in
    --api-url=*) api_url="${arg#*=}" ;;
    --dashboard-url=*) dashboard_url="${arg#*=}" ;;
    -*) echo "Unknown option: $arg" >&2; exit 1 ;;
    *) output_dir="$arg" ;;
  esac
done

# The addresses are written into JavaScript and JSON, so only plain URLs are accepted.
url_pattern='^https?://[A-Za-z0-9.-]+(:[0-9]+)?(/[A-Za-z0-9._~/-]*)?$'
for url in "$api_url" "$dashboard_url"; do
  [[ -z "$url" || "$url" =~ $url_pattern ]] || { echo "Not a usable URL: $url" >&2; exit 1; }
done
api_url="${api_url%/}"

rm -rf "$output_dir"
mkdir -p "$output_dir/src" "$output_dir/icons" "$output_dir/_locales/en" "$output_dir/_locales/ro"

cp "$source_dir/manifest.json" "$output_dir/"
cp "$source_dir/popup.html" "$source_dir/popup.css" "$output_dir/"
cp "$source_dir"/src/*.js "$output_dir/src/"
cp "$source_dir"/icons/*.png "$output_dir/icons/"
# Without these the manifest's __MSG_extensionName__ placeholders stay unresolved and
# Chrome refuses the load, so they are checked below like any other required file.
cp "$source_dir"/_locales/en/messages.json "$output_dir/_locales/en/"
cp "$source_dir"/_locales/ro/messages.json "$output_dir/_locales/ro/"

# `sed -i` differs between GNU and BSD, hence the temporary file.
replace() { sed "$1" "$2" > "$2.tmp" && mv "$2.tmp" "$2"; }

if [ -n "$api_url" ]; then
  replace "s|^export const API_URL = .*|export const API_URL = '$api_url';|" "$output_dir/src/config.js"
  # Chrome blocks the call unless the manifest permits the same address.
  replace "s|\"host_permissions\": \[.*\]|\"host_permissions\": [\"$api_url/*\"]|" "$output_dir/manifest.json"
fi
if [ -n "$dashboard_url" ]; then
  replace "s|^export const DASHBOARD_URL = .*|export const DASHBOARD_URL = '$dashboard_url';|" "$output_dir/src/config.js"
fi

# Every file the manifest and popup reference must exist in the output, or Chrome
# fails the load with an error that does not name the missing file.
missing=0
while IFS= read -r file; do
  [ -f "$output_dir/$file" ] || { echo "MISSING: $file"; missing=1; }
done <<'FILES'
manifest.json
popup.html
popup.css
src/background.js
src/popup.js
src/api.js
src/config.js
src/capture.js
src/i18n.js
_locales/en/messages.json
_locales/ro/messages.json
icons/icon-16.png
icons/icon-32.png
icons/icon-128.png
FILES

[ "$missing" -eq 0 ] || { echo "Build is incomplete."; exit 1; }

echo "Built unpacked extension: $output_dir"
echo "Files: $(find "$output_dir" -type f | wc -l), size: $(du -sh "$output_dir" | cut -f1)"
