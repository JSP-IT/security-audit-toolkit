#!/bin/bash
# Takes the pictures of the README in both languages, with demonstration data in the language of the picture.
# Needs Docker, the image security-audit-toolkit:local, Google Chrome, npm ci in client/, and pdftoppm (poppler-utils).
set -euo pipefail
cd "$(dirname "$0")/.."
port=${PICTURES_PORT:-8511}
project=${PICTURES_PROJECT:-sat-pictures}
compose() { DB_PASSWORD=pictures HTTP_PORT=$port docker compose -p "$project" "$@"; }
trap 'compose down -v >/dev/null 2>&1' EXIT
for language in en fi; do
  folder=$PWD/docs/screenshots
  [ $language = en ] || folder=$folder/fi
  mkdir -p "$folder"
  compose down -v >/dev/null 2>&1
  DEMO_DATA=$language compose up -d --wait
  (cd client && node scripts/screenshots.mjs "http://127.0.0.1:$port" $language "$folder")
  pdftoppm -r 80 -f 1 -l 1 -singlefile -png "$folder/report.pdf" "$folder/report"
  rm "$folder/report.pdf"
done
