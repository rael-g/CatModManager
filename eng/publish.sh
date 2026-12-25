#!/usr/bin/env bash
# Publishes the SDK or one of our plugins, as a tag says: sdk/v<version> or plugin/<id>/v<version>.
#
#   publish.sh pack <tag> <folder>   everything but the push: refuses what must not be published,
#                                    builds, checks, and leaves the package in the empty folder
#   publish.sh push <folder>         pushes that package to nuget.org with NUGET_API_KEY
set -euo pipefail
if [ ! -e /run/.containerenv ] && [ ! -e /.dockerenv ] && [ -z "${GITHUB_ACTIONS:-}" ]; then
    exec distrobox enter dev -- "$(realpath "$0")" "$@"
fi

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
nuget=https://api.nuget.org/v3/index.json
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 UseSharedCompilation=false
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

fail() {
    echo "publish: $*" >&2
    exit 1
}

. "$root/eng/package-checks.sh"

property() {
    dotnet msbuild "$1" -getProperty:"$2" -nodeReuse:false
}

push() {
    local packages=("$1"/*.nupkg)
    [ ${#packages[@]} = 1 ] && [ -f "${packages[0]}" ] || fail "there is not exactly one package in $1"
    [ -n "${NUGET_API_KEY:-}" ] || fail "there is no NUGET_API_KEY"
    dotnet nuget push "${packages[0]}" --api-key "$NUGET_API_KEY" --source "$nuget"
}

# Whether nuget.org has the version. Anything but a clear answer ends the script.
published() {
    local id=${1,,} version=${2,,} index=${CMM_NUGET_INDEX:-$nuget} base status schemes='=https'
    case $index in http://127.0.0.1:*) schemes='=http,https' ;; esac

    base=$(curl -fsS --proto "$schemes" --max-time 60 "$index" | python3 -I -c '
import json, sys
print(next(r["@id"] for r in json.load(sys.stdin)["resources"] if r["@type"] == "PackageBaseAddress/3.0.0"))') \
        || fail "could not ask nuget.org: no answer from $index"
    status=$(curl -sS --proto "$schemes" --max-time 60 -o "$work/versions" -w '%{http_code}' "${base%/}/$id/index.json") \
        || fail "could not ask nuget.org for the versions of $1"

    case $status in
        404) return 1 ;;
        200) ;;
        *) fail "nuget.org answered $status for the versions of $1" ;;
    esac
    python3 -I -c 'import json, sys
sys.exit(0 if sys.argv[2] in json.load(open(sys.argv[1]))["versions"] else 3)' "$work/versions" "$version" && return 0
    [ $? = 3 ] || fail "nuget.org answered something else than the versions of $1"
    return 1
}

pack() {
    local tag=$1 out=$2 id version project built property_name
    local version_pattern='^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$'

    case $tag in
        sdk/v*)
            id=CatModManager.PluginSdk version=${tag#sdk/v}
            project=$root/src/CatModManager.PluginSdk.Package property_name=PluginSdkVersion
            ;;
        plugin/*/v*)
            id=${tag#plugin/} id=${id%/v*} version=${tag##*/v} property_name=Version
            [[ $id =~ ^[A-Za-z0-9_.]+$ ]] || fail "'$tag' names no plugin of ours"
            project=$root/src/plugins/$id/$id.csproj
            [ -f "$project" ] || fail "'$id' is not a plugin of ours"
            [ "$id" != CmmPlugin.SaveManager ] && [ "$(property "$project" IsPackable)" != false ] \
                || fail "$id is not published"
            ;;
        *) fail "'$tag' is not sdk/v<version> nor plugin/<id>/v<version>" ;;
    esac
    [[ $version =~ $version_pattern ]] || fail "'$version' is not a version"

    built=$(property "$project" "$property_name")
    [ "$built" = "$version" ] || fail "the tag says $version and the project of $id says $built"

    git -C "$root" merge-base --is-ancestor HEAD "${CMM_MAIN_REF:-origin/main}" \
        || fail "the commit tagged is not on main"

    ! published "$id" "$version" || fail "$id $version is already on nuget.org: raise the version"

    local sdk
    sdk=$(sdk_version "$root")
    if [ "$id" != CatModManager.PluginSdk ]; then
        published CatModManager.PluginSdk "$sdk" \
            || fail "$id asks for the SDK $sdk, which is not on nuget.org yet: publish the SDK first"
    fi

    mkdir -p "$out"
    ! compgen -G "$out/*.nupkg" >/dev/null || fail "$out already holds a package"

    # eng/ci.sh sets this: it has built and tested the whole repository by itself.
    if [ -z "${CMM_PUBLISH_CHECKED:-}" ]; then
        dotnet build "$root/CatModManager.slnx" -c Release
        dotnet test "$root/tests/CatModManager.Tests" -c Release --no-build --filter "Category!=Visual"
    fi
    if [ "$id" = CatModManager.PluginSdk ]; then
        bash "$root/eng/api.sh" --published || fail "the recorded API is not the one being published"
    fi

    dotnet build "$project" -c Release
    dotnet pack "$project" -c Release --no-build -o "$out"

    local package=$out/$id.$version.nupkg
    [ -f "$package" ] || fail "$id $version was not packed"
    if [ "$id" = CatModManager.PluginSdk ]; then
        expect_sdk "$package"
    else
        expect_ours "$package" "$id" "$(sdk_range "$sdk")"
    fi
    echo "publish: $id $version is packed in $out, and was not pushed"
}

work=$(mktemp -d -t cmm-publish.XXXXXX)
trap 'rm -rf "$work"' EXIT
trap 'exit 130' INT TERM

case "${1:-}:$#" in
    pack:3) pack "$2" "$3" ;;
    push:2) push "$2" ;;
    *) fail "usage: publish.sh pack <tag> <folder> | push <folder>" ;;
esac
