#!/usr/bin/env bash
# Runs a command (a build, a test, a preview) against a work folder of base instead of the copy in base/, so a part of base can be tried here at once:
#   BASE_WORK=<folder of the base repository> scripts/with-base.sh dotnet build src/Jularr.Frontend -c Release
# What is committed here always builds with the copy in base/ (scripts/sync-base.sh of the base repository renews it).
set -euo pipefail
work=$(realpath "${BASE_WORK:?name the work folder of base in BASE_WORK}")
[ -f "$work/src/Base.Ui/Base.Ui.csproj" ] || { echo "with-base: $work is no base repository" >&2; exit 2; }
# MSBuild takes both from the environment; the icon is what Directory.Build.props sets for the copy
export BaseRoot="$work/" BaseAppIcon=jularr
exec "$@"
