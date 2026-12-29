#!/usr/bin/env bash
# A local Jularr with the old and the new pages in one program (JULARR_NEW_PAGES=all) and made-up audiobooks that went the real way (files in a library, scan, recognised, playable).
#   scripts/web-preview.sh start    builds, starts Jularr and the fake catalog, sets the people and the library up the first time, scans
#   scripts/web-preview.sh stop     stops them; the database and the folders stay
#   scripts/web-preview.sh status   says what runs
#   scripts/web-preview.sh reset    stops them and removes the preview's database, files and passwords
# Loopback only. Its own database "jularr_preview_audio" on the isolated test server; keys, setup code and throwaway passwords are made at the first
# start and kept in ~/.local/share/jularr-preview (never in the repository). Ports: PREVIEW_PORT (8183), then +1 for the fake catalog.
# PREVIEW_NAME (lowercase letters, digits, dashes) runs a second preview beside it: database "jularr_preview_<name>", folder ~/.local/share/jularr-preview-<name>.
set -euo pipefail
repo="$(cd "$(dirname "$0")/.." && pwd)"
name="${PREVIEW_NAME:-audio}"
# checked before anything is done: "reset" drops the database of this name
[[ "${name}" =~ ^[a-z0-9]([a-z0-9-]{0,30}[a-z0-9])?$ ]] || { echo "PREVIEW_NAME takes lowercase letters, digits and dashes." >&2; exit 2; }
home="${HOME}/.local/share/jularr-preview"
[[ "${name}" == audio ]] || home="${home}-${name}"
database="jularr_preview_${name//-/_}"
server="Host=127.0.0.1;Port=15433;Username=jularr_test;Password=isolated-test-password"
front="${PREVIEW_PORT:-8183}"; catalog=$((front + 1))
address="http://127.0.0.1:${front}"
export PATH="${HOME}/.dotnet:${HOME}/.local/bin:${PATH}" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export TMPDIR="${TMPDIR:-${HOME}/.cache/jularr-tmp}"

running() { [[ -f "${home}/$1.pid" ]] && kill -0 "$(cat "${home}/$1.pid")" 2>/dev/null; }

stop() {
  for part in host catalog; do
    if running "${part}"; then
      pid="$(cat "${home}/${part}.pid")"
      kill -TERM "${pid}" 2>/dev/null || true
      for _ in $(seq 40); do kill -0 "${pid}" 2>/dev/null || break; sleep 0.5; done
      kill -KILL "${pid}" 2>/dev/null || true
    fi
    rm -f "${home}/${part}.pid"
  done
}

status() {
  for part in host catalog; do echo "${part}: $(running "${part}" && echo "runs (pid $(cat "${home}/${part}.pid"))" || echo stopped)"; done
  if running host; then echo "address ${address}; sign-in and throwaway passwords: ${home}/secrets.env"; fi
}

reset() {
  stop
  if [[ -f "${home}/bin/helper/web-preview.dll" ]]; then
    JULARR_PREVIEW_ADMIN_DB="${server};Database=jularr_test_admin" JULARR_PREVIEW_DB_NAME="${database}" dotnet "${home}/bin/helper/web-preview.dll" database drop
  fi
  rm -rf "${home}"
}

# Builds run through the machine's job queue where there is one.
heavy() { if command -v devq >/dev/null; then nice -n 10 devq "$@"; else nice -n 10 "$@"; fi; }

# Starts one part detached, with its environment given as NAME=value words before the command.
launch() {
  local part="$1" folder="$2"; shift 2
  (cd "${folder}" && exec setsid env "$@" >"${home}/${part}.log" 2>&1 </dev/null) &
  echo $! >"${home}/${part}.pid"
}

answers() {
  local url="$1" part="$2"
  for _ in $(seq 240); do
    running "${part}" || break
    curl -fsS -o /dev/null --max-time 5 "${url}" 2>/dev/null && return 0
    sleep 1
  done
  echo "The ${part} host did not answer; see ${home}/${part}.log" >&2
  return 1
}

start() {
  if running catalog && running host; then status; return; fi
  stop
  for port in "${front}" "${catalog}"; do
    if ss -ltn | awk '{print $4}' | grep -qE "[:.]${port}\$"; then echo "Port ${port} is taken; set PREVIEW_PORT." >&2; exit 1; fi
  done
  mkdir -p "${home}/data" "${home}/base" "${home}/storage/books" "${home}/bin" "${TMPDIR}"
  chmod 700 "${home}"

  if [[ ! -f "${home}/secrets.env" ]]; then
    random() { head -c "$1" /dev/urandom | base64 -w0 | tr '+/' '-_' | tr -d '='; }
    (umask 077; cat >"${home}/secrets.env" <<EOF
BASE_SECRET_KEY=$(head -c 32 /dev/urandom | base64 -w0)
BASE_SETUP_CODE=$(random 18)
OWNER_USER=owner
OWNER_PASSWORD=Pv1-$(random 18)
SECOND_USER=listener
SECOND_PASSWORD=Pv2-$(random 18)
EOF
    )
  fi
  # shellcheck disable=SC1091
  source "${home}/secrets.env"

  eval "$(bash "${repo}/scripts/local-ffmpeg.sh")"
  bash "${repo}/scripts/web-preview-media.sh" "${home}/storage/books"

  echo "Building Jularr and the fake catalog..."
  local flags=(-c Release -m:2 -nodeReuse:false -p:UseSharedCompilation=false -p:RunAnalyzers=false -nologo -clp:ErrorsOnly)
  heavy dotnet build "${repo}/src/Jularr.Frontend" "${flags[@]}"
  rm -rf "${home}/bin/helper"
  heavy dotnet publish "${repo}/scripts/web-preview.cs" -o "${home}/bin/helper" --verbosity quiet

  local helper="${home}/bin/helper/web-preview.dll"
  JULARR_PREVIEW_ADMIN_DB="${server};Database=jularr_test_admin" JULARR_PREVIEW_DB_NAME="${database}" dotnet "${helper}" database

  launch catalog "${home}/bin/helper" CATALOG_PORT="${catalog}" dotnet "${helper}"

  # Every provider is the preview's fake: a lookup it does not know finds nothing, and nothing goes to the internet.
  local shared=(ASPNETCORE_ENVIRONMENT=Production JULARR_DB="${server};Database=${database}" DataPath="${home}/data"
    Storage__MountRoot="${home}/storage" Storage__RequireMountPoint=false Storage__LocalPaths__0="${home}/storage"
    Media__FfmpegPath="${JULARR_TEST_FFMPEG}" Media__FfprobePath="$(dirname "${JULARR_TEST_FFMPEG}")/ffprobe" Logging__LogLevel__Default=Warning)
  local provider
  for provider in Tmdb Tvdb MusicBrainz AniList AniListAccount OpenLibrary Hardcover AcoustId Fanart AnimeMappings AnimeDubs Libretro OcrModels; do
    local path="none/"; [[ "${provider}" == OpenLibrary ]] && path="openlibrary/"
    shared+=("Providers__${provider}=http://127.0.0.1:${catalog}/${path}")
  done

  launch host "${repo}/src/Jularr.Frontend" "${shared[@]}" ASPNETCORE_URLS="${address}" JULARR_NEW_PAGES=all BASE_DATA="${home}/base" \
    BASE_SECRET_KEY="${BASE_SECRET_KEY}" BASE_SETUP_CODE="${BASE_SETUP_CODE}" dotnet bin/Release/net10.0/Jularr.Frontend.dll
  answers "${address}/health/ready" host

  python3 -u "${repo}/scripts/web-preview-client.py" setup "${address}" "${home}"
  echo "Jularr preview: ${address} (fake catalog ${catalog}); stop with scripts/web-preview.sh stop"
  echo "Sign-in names and throwaway passwords: ${home}/secrets.env"
}

case "${1:-}" in
  start) start ;;
  stop) stop; echo "Stopped." ;;
  status) status ;;
  reset) reset; echo "Removed." ;;
  *) sed -n '2,9p' "$0" | sed 's/^# \{0,1\}//'; exit 2 ;;
esac
