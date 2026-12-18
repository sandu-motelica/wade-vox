#!/usr/bin/env bash
# Builds the unpacked Chrome extension into dist/extension/.
#
# The source folder cannot be loaded as-is: apps/extension/dev/ holds the preview
# harness and ~580 KB of captured pages used for screenshots, none of which belong in
# a shipped extension. This copies only the files the extension actually loads.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
source_dir="$root/apps/extension"
output_dir="${1:-$root/dist/extension}"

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
