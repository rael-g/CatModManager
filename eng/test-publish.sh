#!/usr/bin/env bash
# Runs publish.sh, short of the push, for the SDK and every plugin of ours against a nuget.org made
# here, and each thing it refuses. Then checks that the application publishes with no plugin in it.
# Needs the solution built.
set -euo pipefail
if [ ! -e /run/.containerenv ] && [ ! -e /.dockerenv ]; then
    exec distrobox enter dev -- "$(realpath "$0")" "$@"
fi

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
work=$(mktemp -d -t cmm-publish-test.XXXXXX)
trap 'kill $(jobs -p) 2>/dev/null; wait; rm -rf "$work"' EXIT
trap 'exit 130' INT TERM

fail() {
    echo "publish test: $*" >&2
    exit 1
}

. "$root/eng/package-checks.sh"

mkdir -p "$work/nuget/v3"
python3 -u -m http.server 0 --bind 127.0.0.1 --directory "$work/nuget" >"$work/server.out" 2>&1 &
deadline=$((SECONDS + 60))
until grep -q ' port [0-9]' "$work/server.out"; do
    [ $SECONDS -lt $deadline ] || fail "the server did not start"
    sleep 0.1
done
url=http://127.0.0.1:$(sed -n 's/.* port \([0-9]*\).*/\1/p' "$work/server.out")
printf '{"resources":[{"@id":"%s/flat/","@type":"PackageBaseAddress/3.0.0"}]}' "$url" >"$work/nuget/v3/index.json"

# What the made nuget.org has: has <id> <version>, or nothing of anything after forget.
has() {
    mkdir -p "$work/nuget/flat/${1,,}"
    printf '{"versions":["%s"]}' "$2" >"$work/nuget/flat/${1,,}/index.json"
}
forget() { rm -rf "$work/nuget/flat"; }

export CMM_NUGET_INDEX=$url/v3/index.json CMM_MAIN_REF=HEAD CMM_PUBLISH_CHECKED=1 CMM_NO_BUILD=1
export no_proxy=127.0.0.1
unset NUGET_API_KEY

# The application as it is shipped, from a copy so that nothing building here is disturbed. Without the
# runtime of .NET, which holds nothing of ours.
application() {
    local rid out found
    mkdir "$work/source"
    git -C "$root" ls-files -z --cached --others --exclude-standard \
        | tar -C "$root" --null --ignore-failed-read -T - -cf - | tar -C "$work/source" -xf -
    for rid in linux-x64 win-x64; do
        out=$work/app-$rid
        dotnet publish "$work/source/src/CatModManager.Ui" -c Release -r "$rid" --self-contained false \
            -p:UseAppHost=false --ignore-failed-sources -nodeReuse:false -o "$out" >"$work/app.out" 2>&1 \
            || { cat "$work/app.out" >&2; fail "the application did not publish for $rid"; }
        [ -f "$out/CatModManager.dll" ] || fail "nothing was published for $rid"
        found=$(cd "$out" && find . -iname 'CmmPlugin*' -o -name dev-plugins.txt -o -iname '*PluginSdk.Build*' \
            -o -iname '*PluginSdk.targets' -o -iname '*PluginSdk.props' -o -iname '*SharedLibraries.txt')
        [ -z "$found" ] || fail "the application for $rid holds: $found"
        ! grep -qE 'CmmPlugin|PluginSdk\.Build' "$out/CatModManager.deps.json" \
            || fail "the application for $rid depends on a plugin or on the build of the SDK"
    done
    echo "publish test: the application holds no plugin for linux-x64 nor win-x64"
}

application &
app=$!

publish() {
    bash "$root/eng/publish.sh" "$@" >"$work/out" 2>&1
}

packs() {
    publish pack "$1" "$work/packed/$2" || { cat "$work/out" >&2; fail "$1 was refused"; }
}

# refused <what it must say> <tag> [NAME=value ...]
refused() {
    local says=$1 tag=$2
    shift 2
    ! env "$@" bash "$root/eng/publish.sh" pack "$tag" "$work/refused" >"$work/out" 2>&1 || fail "$tag was not refused"
    grep -qF "publish: $says" "$work/out" || { cat "$work/out" >&2; fail "$tag: did not say '$says'"; }
    ! compgen -G "$work/refused/*.nupkg" >/dev/null || fail "$tag was refused and packed"
}

version() {
    dotnet msbuild "$1" -getProperty:Version -nodeReuse:false
}

sdk=$(sdk_version "$root")
plugin=CmmPlugin.REEngine
own=$(version "$root/src/plugins/$plugin")

refused "'v1.0.0' is not" v1.0.0
refused "'CmmPlugin.Nope' is not a plugin of ours" plugin/CmmPlugin.Nope/v0.1.0
refused "'plugin/../x/v0.1.0' names no plugin" plugin/../x/v0.1.0
refused "CmmPlugin.SaveManager is not published" "plugin/CmmPlugin.SaveManager/v$own"
refused "the tag says 9.9.9" "plugin/$plugin/v9.9.9"
refused "the tag says 9.9.9" sdk/v9.9.9
refused "the commit tagged is not on main" "sdk/v$sdk" CMM_MAIN_REF=HEAD~1
refused "$plugin asks for the SDK $sdk, which is not on nuget.org yet" "plugin/$plugin/v$own"
refused "could not ask nuget.org" "sdk/v$sdk" CMM_NUGET_INDEX=http://127.0.0.1:9/v3/index.json
sed '0,/^type /{s/^type .*/&\ntype CatModManager.PluginSdk.IGone | interface/}' "$root/eng/sdk-api.txt" >"$work/api.txt"
refused "the recorded API is not the one being published" "sdk/v$sdk" CMM_API_RECORD="$work/api.txt"

has CatModManager.PluginSdk "$sdk"
has "$plugin" "$own"
refused "CatModManager.PluginSdk $sdk is already on nuget.org" "sdk/v$sdk"
refused "$plugin $own is already on nuget.org" "plugin/$plugin/v$own"

! publish push "$work/refused" || fail "pushed nothing"

forget
packs "sdk/v$sdk" sdk
! publish push "$work/packed/sdk" || fail "pushed with no key"
grep -qF "publish: there is no NUGET_API_KEY" "$work/out" || fail "a push with no key did not say so"

# The SDK packed above built what the plugins share, so they build side by side.
has CatModManager.PluginSdk "$sdk"
packing=()
for project in "$root"/src/plugins/*/; do
    id=$(basename "$project")
    [ "$id" != CmmPlugin.SaveManager ] || continue
    bash "$root/eng/publish.sh" pack "plugin/$id/v$(version "$project")" "$work/packed/$id" >"$work/$id.log" 2>&1 &
    packing+=("$!:$id")
done
for job in "${packing[@]}"; do
    wait "${job%:*}" || { cat "$work/${job#*:}.log" >&2; fail "${job#*:} was refused"; }
done
echo "publish test: every refusal, and the SDK and ours packed"

wait "$app" || fail "the application as shipped is not as it should be"

