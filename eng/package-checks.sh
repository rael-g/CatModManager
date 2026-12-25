# What the packages of the SDK and of a plugin must hold. Sourced by the scripts that pack them,
# which define fail.

sdk_version() {
    dotnet msbuild "$1/src/CatModManager.PluginSdk" -getProperty:PluginSdkVersion -nodeReuse:false
}

# The versions of the SDK a plugin packed with this one asks for.
sdk_range() {
    local major minor
    IFS=. read -r major minor _ <<<"$1"
    if [ "$major" = 0 ]; then echo "[$1, 0.$((minor + 1)).0)"; else echo "[$1, $((major + 1)).0.0)"; fi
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

# <package> <id> <range of the SDK>
expect_plugin() {
    local package=$1 id=$2 range=$3 nuspec
    [ -f "$package" ] || fail "$id was not packed"
    nuspec=$(unzip -p "$package" '*.nuspec')
    grep -q '<packageType name="CmmPlugin"' <<<"$nuspec" || fail "$id is not of the type CmmPlugin"
    grep -q '<title>' <<<"$nuspec" || fail "$id has no title"
    [ "$(grep -c '<dependency ' <<<"$nuspec")" = 1 ] || fail "$id does not depend on the SDK alone"
    grep -qF "id=\"CatModManager.PluginSdk\" version=\"$range\"" <<<"$nuspec" \
        || fail "$id does not depend on the SDK $range"
}

expect_sdk() {
    local expected="README.md tasks/net10.0/CatModManager.PluginSdk.Build.dll" file assembly
    for file in props targets SharedLibraries.txt; do
        expected+=" build/CatModManager.PluginSdk.$file"
    done
    for assembly in PluginSdk Theme Capabilities; do
        expected+=" lib/net10.0/CatModManager.$assembly.dll lib/net10.0/CatModManager.$assembly.xml"
    done
    expect_files "$1" "$expected"
}

# <package> <id of one of ours> <range of the SDK>
expect_ours() {
    local package=$1 id=$2 file
    expect_plugin "$package" "$id" "$3"
    if [ "$id" != CmmPlugin.NexusMods ]; then
        expect_files "$package" "plugin/$id.dll plugin/$id.deps.json"
        return
    fi
    for file in "plugin/$id.dll" "plugin/$id.deps.json" plugin/Microsoft.Data.Sqlite.dll \
        plugin/runtimes/linux-x64/native/libe_sqlite3.so plugin/runtimes/win-x64/native/e_sqlite3.dll; do
        holds "$package" | grep -qxF "$file" || fail "$id lacks $file"
    done
    ! holds "$package" | grep -qvE '^plugin/' || fail "$id holds files outside plugin/"
    ! holds "$package" | grep -E '/(CatModManager|Avalonia|CommunityToolkit|MicroCom)[^/]*$' \
        || fail "$id holds a shared library"
}
