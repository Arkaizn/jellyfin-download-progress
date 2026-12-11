#!/usr/bin/env bash
# Runs a headless browser script from test/e2e/browser inside the Playwright container (nothing on the host).
#   scripts/browser.sh dom_dump.mjs
set -euo pipefail
cd "$(dirname "$0")/.."
[ -d web/node_modules/playwright ] || (cd web && npm ci --silent)
[ -e test/e2e/browser/node_modules ] || ln -s ../../../web/node_modules test/e2e/browser/node_modules
docker run --rm --network host --ipc host -u "$(id -u):$(id -g)" -e HOME=/tmp \
  -v "$PWD":/w -w /w/test/e2e/browser \
  mcr.microsoft.com/playwright:v1.66.0-noble node "$@"
