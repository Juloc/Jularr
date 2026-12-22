#!/usr/bin/env bash
# Proves the real way on the running preview (scripts/web-preview.sh start): scan, audiobooks, covers, playing with ranges, places, two people. About a minute.
set -euo pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
exec python3 "${repo}/scripts/web-preview-client.py" check "http://127.0.0.1:${PREVIEW_PORT:-8183}" "${HOME}/.local/share/jularr-preview"
