#!/usr/bin/env bash
set -euo pipefail

required_identity='Juloc <25334456+Juloc@users.noreply.github.com>'
forbidden_trailer_pattern='^[[:space:]]*co-authored-by:|^[[:space:]]*(author|generated-by|assisted-by):.*(claude|julocae|chatgpt|codex|copilot|anthropic|openai)'

failures=0

verify_identity() {
  local label="$1"
  local value="$2"

  if [[ "${value%%>*}>" != "$required_identity" ]]; then
    echo "Authorship verification failed: ${label} must be exactly ${required_identity}." >&2
    failures=1
  fi
}

fail_if_forbidden_trailer() {
  local message="$1"

  if printf '%s\n' "$message" | grep -Eiq "$forbidden_trailer_pattern"; then
    echo "Authorship verification failed: commit messages must not contain co-author or AI attribution trailers." >&2
    failures=1
  fi
}

verify_current_identity_and_message() {
  local message_file="$1"

  test -f "$message_file" || { echo "Authorship verification failed: commit message file was not found." >&2; exit 2; }
  verify_identity "author identity" "$(git var GIT_AUTHOR_IDENT)"
  verify_identity "committer identity" "$(git var GIT_COMMITTER_IDENT)"
  fail_if_forbidden_trailer "$(<"$message_file")"
}

verify_commit_range() {
  local range="$1"
  local commit
  shift
  local revisions=("$range")
  local excluded

  # Every further argument is a public commit whose history is not checked again.
  for excluded in "$@"; do
    revisions+=("^${excluded}")
  done

  while IFS= read -r commit; do
    verify_identity "author of ${commit}" "$(git show -s --format='%an <%ae>' "$commit")"
    # GitHub itself is the committer of squash and merge commits made on github.com; the author is still verified.
    committer="$(git show -s --format='%cn <%ce>' "$commit")"
    if [[ "$committer" != 'GitHub <noreply@github.com>' ]]; then
      verify_identity "committer of ${commit}" "$committer"
    fi
    fail_if_forbidden_trailer "$(git show -s --format='%B' "$commit")"
  done < <(git rev-list "${revisions[@]}")
}

case "${1:-}" in
  --message-file)
    test "$#" -eq 2 || { echo "Usage: $0 --message-file <path>" >&2; exit 2; }
    verify_current_identity_and_message "$2"
    ;;
  --range)
    test "$#" -ge 2 || { echo "Usage: $0 --range <git-range> [--exclude <existing-base-sha>]..." >&2; exit 2; }
    range="$2"
    shift 2
    excludes=()
    while [[ "$#" -gt 0 ]]; do
      if [[ "$1" == --exclude && "$#" -ge 2 && "$2" =~ ^[0-9a-f]{40}$ ]]; then
        excludes+=("$2")
        shift 2
      else
        echo "Usage: $0 --range <git-range> [--exclude <existing-base-sha>]..." >&2
        exit 2
      fi
    done
    verify_commit_range "$range" "${excludes[@]}"
    ;;
  *)
    echo "Usage: $0 --message-file <path> | --range <git-range>" >&2
    exit 2
    ;;
esac

exit "$failures"
