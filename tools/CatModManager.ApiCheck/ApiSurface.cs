namespace CatModManager.ApiCheck;

/// <summary>What a subclass or an implementation has to do about a member.</summary>
public enum Overriding
{
    No,

    /// <summary>It may: a virtual member, or one of an interface with a default implementation.</summary>
    May,

    Must,
}

/// <param name="Declaration">What kind of type it is, as in "sealed class".</param>
public sealed record ApiType(string Declaration)
{
    public HashSet<string> Bases { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, Overriding> Members { get; } = new(StringComparer.Ordinal);
}

/// <summary>The public API of the SDK, with the version that carries it.</summary>
public sealed class ApiSurface(Version version)
{
    public Version Version { get; } = version;

    /// <summary>The libraries whose major version is part of the contract.</summary>
    public SortedDictionary<string, Version> Dependencies { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, ApiType> Types { get; } = new(StringComparer.Ordinal);

    public string Write()
    {
        var lines = new List<string> { $"version {Version}" };
        lines.AddRange(Dependencies.Select(d => $"dependency {d.Key} {d.Value}"));
        foreach (var (name, type) in Types)
        {
            lines.Add($"type {name} | {type.Declaration}");
            lines.AddRange(type.Bases.Order(StringComparer.Ordinal).Select(b => $"  base {b}"));
            lines.AddRange(type.Members.OrderBy(m => m.Key, StringComparer.Ordinal)
                .Select(m => $"  {m.Value.ToString().ToLowerInvariant()} {m.Key}"));
        }
        return string.Concat(lines.Select(l => l + "\n"));
    }

    public static ApiSurface Parse(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        var surface = new ApiSurface(Version.Parse(lines[0].Split(' ')[1]));
        ApiType? type = null;
        foreach (var line in lines.Skip(1))
        {
            var words = line.TrimStart().Split(' ', 2);
            switch (words[0])
            {
                case "dependency":
                    var dependency = words[1].Split(' ');
                    surface.Dependencies[dependency[0]] = Version.Parse(dependency[1]);
                    break;
                case "type":
                    var declared = words[1].Split(" | ", 2);
                    surface.Types[declared[0]] = type = new ApiType(declared[1]);
                    break;
                case "base":
                    type!.Bases.Add(words[1]);
                    break;
                default:
                    type!.Members[words[1]] = Enum.Parse<Overriding>(words[0], ignoreCase: true);
                    break;
            }
        }
        return surface;
    }
}
