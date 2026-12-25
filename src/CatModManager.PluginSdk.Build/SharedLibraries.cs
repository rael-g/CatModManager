namespace CatModManager.PluginSdk.Build;

/// <summary>
/// The list of the libraries the application provides to every plugin, one "id version" a line, the
/// SDK first.
/// </summary>
internal sealed record SharedLibraries(string SdkId, string SdkVersion, IReadOnlyDictionary<string, string> Versions)
{
    public static SharedLibraries Read(string path)
    {
        var lines = File.ReadAllLines(path).Select(l => l.Split(' ')).ToList();
        return new SharedLibraries(lines[0][0], lines[0][1],
            lines.ToDictionary(l => l[0], l => l[1], StringComparer.OrdinalIgnoreCase));
    }
}
