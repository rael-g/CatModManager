#!/usr/bin/env bash
# Packs the SDK, our plugins and a plugin of somebody else, checks what each package holds, that they
# install and load in the application, and that packing refuses what cannot be published. Needs the
# solution built.
set -euo pipefail
if [ ! -e /run/.containerenv ] && [ ! -e /.dockerenv ]; then
    exec distrobox enter dev -- "$(realpath "$0")" "$@"
fi

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
work=$(mktemp -d -t cmm-packages.XXXXXX)
trap 'rm -rf "$work"' EXIT
trap 'exit 130' INT TERM
feed=$work/feed
cache=${NUGET_PACKAGES:-$HOME/.nuget/packages}

fail() {
    echo "packages: $*" >&2
    exit 1
}

quietly() {
    "$@" >"$work/out" 2>&1 || { cat "$work/out" >&2; fail "$* failed"; }
}

# The files of a package, without what NuGet adds to every one.
holds() {
    unzip -Z1 "$1" | grep -vE '^(_rels/|package/|\[Content_Types\]|[^/]*\.nuspec$)' | LC_ALL=C sort
}

expect_files() {
    local package=$1 wanted=$2
    diff <(tr ' ' '\n' <<<"$wanted" | LC_ALL=C sort) <(holds "$package") \
        || fail "$(basename "$package") does not hold what it should (< expected, > found)"
}

expect_plugin() {
    local package=$1 id=$2 nuspec
    [ -f "$package" ] || fail "$id was not packed"
    nuspec=$(unzip -p "$package" '*.nuspec')
    grep -q '<packageType name="CmmPlugin"' <<<"$nuspec" || fail "$id is not of the type CmmPlugin"
    grep -q '<title>' <<<"$nuspec" || fail "$id has no title"
    [ "$(grep -c '<dependency ' <<<"$nuspec")" = 1 ] || fail "$id does not depend on the SDK alone"
    grep -qF "id=\"CatModManager.PluginSdk\" version=\"$range\"" <<<"$nuspec" \
        || fail "$id does not depend on the SDK $range"
}

version=$(dotnet msbuild "$root/src/CatModManager.PluginSdk" -getProperty:PluginSdkVersion -nodeReuse:false)
IFS=. read -r major minor _ <<<"$version"
if [ "$major" = 0 ]; then range="[$version, 0.$((minor + 1)).0)"; else range="[$version, $((major + 1)).0.0)"; fi

quietly dotnet pack "$root/src/CatModManager.PluginSdk.Package" -c Debug --no-build -o "$feed"
sdk=$feed/CatModManager.PluginSdk.$version.nupkg
expected="README.md tasks/net10.0/CatModManager.PluginSdk.Build.dll"
for file in props targets SharedLibraries.txt; do
    expected+=" build/CatModManager.PluginSdk.$file"
done
for assembly in PluginSdk Theme Capabilities; do
    expected+=" lib/net10.0/CatModManager.$assembly.dll lib/net10.0/CatModManager.$assembly.xml"
done
expect_files "$sdk" "$expected"

packing=()
for project in "$root"/src/plugins/*/; do
    dotnet pack "$project" -c Debug --no-build -o "$feed" >"$work/$(basename "$project").log" 2>&1 &
    packing+=("$!:$(basename "$project")")
done
for job in "${packing[@]}"; do
    wait "${job%:*}" || { cat "$work/${job#*:}.log" >&2; fail "${job#*:} did not pack"; }
done

! compgen -G "$feed/CmmPlugin.SaveManager.*" >/dev/null || fail "SaveManager is not to be packed"
for name in BethesdaTools FomodInstaller NexusCollections NexusMods REEngine; do
    id=CmmPlugin.$name
    package=$(echo "$feed/$id".[0-9]*.nupkg)
    expect_plugin "$package" "$id"
    if [ "$name" = NexusMods ]; then
        for file in "plugin/$id.dll" "plugin/$id.deps.json" plugin/Microsoft.Data.Sqlite.dll \
            plugin/runtimes/linux-x64/native/libe_sqlite3.so plugin/runtimes/win-x64/native/e_sqlite3.dll; do
            holds "$package" | grep -qxF "$file" || fail "$id lacks $file"
        done
        ! holds "$package" | grep -qvE '^plugin/' || fail "$id holds files outside plugin/"
        ! holds "$package" | grep -E '/(CatModManager|Avalonia|CommunityToolkit|MicroCom)[^/]*$' \
            || fail "$id holds a shared library"
    else
        expect_files "$package" "plugin/$id.dll plugin/$id.deps.json"
    fi
done

# Somebody else's plugin: out of the repository, with nothing of it but the packages. The package
# folder starts empty, so that no SDK packed before stands in for the one packed here.
sample=$work/SamplePlugin
cp -r "$root/tests/SamplePlugin" "$sample"
rm -rf "$sample/bin" "$sample/obj"
cat >"$work/nuget.config" <<CONFIG
<configuration>
  <packageSources>
    <clear />
    <add key="made-here" value="$feed" />
    <add key="cache" value="$cache" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="made-here"><package pattern="CatModManager.*" /></packageSource>
    <packageSource key="cache"><package pattern="*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
CONFIG
export NUGET_PACKAGES=$work/packages
quietly dotnet restore "$sample" --ignore-failed-sources
quietly dotnet pack "$sample" --no-restore -o "$work/sample"
expect_plugin "$work/sample/SamplePlugin.1.0.0.nupkg" SamplePlugin
expect_files "$work/sample/SamplePlugin.1.0.0.nupkg" "plugin/SamplePlugin.dll plugin/SamplePlugin.deps.json"

# The application and the tests that install are those built with the repository's own packages.
NUGET_PACKAGES=$cache bash "$root/eng/app.sh" installed "$feed"/CmmPlugin.*.nupkg "$work/sample/SamplePlugin.1.0.0.nupkg" \
    || fail "the packages do not load in the application"

refused() {
    local code=$1 what=$2
    shift 2
    ! dotnet pack "$sample" --no-restore -o "$work/refused" "$@" >"$work/out" 2>&1 || fail "$what was packed"
    grep -qE "error $code:" "$work/out" || { cat "$work/out" >&2; fail "$what: no error $code"; }
}

refused CMM001 "an id that is not the assembly name" -p:PackageId=Another.Id
refused CMM003 "a plugin with no author" -p:Authors=
refused CMM004 "a plugin with no description" -p:Description=

printf 'CatModManager.PluginSdk %s\nAvalonia 12.0.0\n' "$version" >"$work/earlier.txt"
refused CMM005 "a shared library later than the SDK's" -p:CmmSharedLibrariesFile="$work/earlier.txt"

sed -i '/<Version>/d' "$sample/SamplePlugin.csproj"
refused CMM002 "a plugin with no version"
cp "$root/tests/SamplePlugin/SamplePlugin.csproj" "$sample/"

sed -i 's/ : ICmmPlugin$//' "$sample/SamplePlugin.cs"
refused CMM006 "a plugin with no ICmmPlugin"
cp "$root/tests/SamplePlugin/SamplePlugin.cs" "$sample/"

cat >"$sample/Second.cs" <<'SOURCE'
using CatModManager.PluginSdk;

namespace SamplePlugin;

public abstract class Base : ICmmPlugin
{
    public void Initialize(IPluginContext context) { }
}

public sealed class Second : Base;
SOURCE
refused CMM007 "a plugin with two ICmmPlugin"

echo "packages: the SDK $version, ours and a plugin from outside are as they should be"
