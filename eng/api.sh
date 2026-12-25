#!/usr/bin/env bash
# Fails on a break of the plugin SDK that its version does not tell. --update records the current API.
# --published also fails unless the recorded API is exactly the current one, for publishing the SDK.
set -euo pipefail
if [ ! -e /run/.containerenv ] && [ ! -e /.dockerenv ] && [ -z "${GITHUB_ACTIONS:-}" ]; then
    exec distrobox enter dev -- "$(realpath "$0")" "$@"
fi

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
dotnet run --project "$root/tools/CatModManager.ApiCheck" ${CMM_NO_BUILD:+--no-build} -- "${CMM_API_RECORD:-$root/eng/sdk-api.txt}" "$@"
