#!/usr/bin/env bash
# Runs pg_dump or pg_restore of the isolated test server inside its container, so the tool always matches the server version (a newer server
# refuses a dump by an older local pg_dump). Called with the arguments of PostgresBackupTools, so it also fits Backup:PgDumpPath / PgRestorePath
# through the wrappers that scripts/test-instance.sh start writes.
#   scripts/test-pg-tool.sh pg_dump    [--file=<path>] [--host/--port dropped] ...   the dump goes through stdout to <path>
#   scripts/test-pg-tool.sh pg_restore [options] [-- <file>]                          the file goes through stdin
# No new container: it uses `docker exec` on JULARR_TEST_PG_CONTAINER (default jularr-test-pg).
set -euo pipefail
container="${JULARR_TEST_PG_CONTAINER:-jularr-test-pg}"
tool="${1:?pg_dump or pg_restore}"; shift
[[ "${tool}" == pg_dump || "${tool}" == pg_restore ]] || { echo "Only pg_dump and pg_restore." >&2; exit 2; }
password="${PGPASSWORD:-isolated-test-password}"

args=(); file=""; input=""; rest=0
while (($#)); do
  if ((rest)); then input="$1"; shift; continue; fi
  case "$1" in
    --) rest=1 ;;
    --host=*|--port=*) ;;
    --host|--port) shift ;;
    --file=*) file="${1#--file=}" ;;
    --file) shift; file="$1" ;;
    *) args+=("$1") ;;
  esac
  shift
done

if [[ "${tool}" == pg_dump ]]; then
  [[ -n "${file}" ]] || { echo "pg_dump needs --file=<path>." >&2; exit 2; }
  # A failed dump leaves no half file behind.
  if docker exec -i -e PGPASSWORD="${password}" "${container}" pg_dump "${args[@]}" > "${file}.part"; then mv "${file}.part" "${file}"
  else status=$?; rm -f "${file}.part"; exit "${status}"; fi
else
  [[ -n "${input}" ]] || { echo "pg_restore needs a file after --." >&2; exit 2; }
  docker exec -i -e PGPASSWORD="${password}" "${container}" pg_restore "${args[@]}" < "${input}"
fi
