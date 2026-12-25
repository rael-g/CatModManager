namespace CatModManager.ApiCheck;

public static class ApiComparison
{
    /// <summary>
    /// What in <paramref name="current"/> breaks a plugin made for <paramref name="baseline"/>,
    /// whatever its version says.
    /// </summary>
    /// <param name="pluginsImplement">The interfaces of the current SDK that plugins implement.</param>
    public static IReadOnlyList<string> Breaks(
        ApiSurface baseline, ApiSurface current, IReadOnlySet<string> pluginsImplement)
    {
        var breaks = new List<string>();

        foreach (var (name, was) in baseline.Dependencies)
        {
            if (!current.Dependencies.TryGetValue(name, out var now))
                breaks.Add($"{name}: no longer a shared library");
            else if (now.Major != was.Major)
                breaks.Add($"{name}: another major version, {was} became {now}");
        }

        foreach (var (name, was) in baseline.Types)
        {
            if (!current.Types.TryGetValue(name, out var now))
            {
                breaks.Add($"{name}: removed");
                continue;
            }
            Compare(name, was, now, pluginsImplement.Contains(name), breaks);
        }

        return breaks;
    }

    /// <summary>Whether a plugin made for <paramref name="was"/> is told apart from one for <paramref name="now"/>.</summary>
    public static bool SaysItBreaks(Version was, Version now) =>
        now.Major > was.Major || now.Major == 0 && was.Major == 0 && now.Minor > was.Minor;

    /// <summary>The first version that may break a plugin made for <paramref name="version"/>.</summary>
    public static Version NextBreaking(Version version) =>
        version.Major == 0 ? new Version(0, version.Minor + 1, 0) : new Version(version.Major + 1, 0, 0);

    private static void Compare(string name, ApiType was, ApiType now, bool pluginsImplement, List<string> breaks)
    {
        var isInterface = now.Declaration.StartsWith("interface", StringComparison.Ordinal);

        if (was.Declaration != now.Declaration && was.Declaration != "sealed " + now.Declaration)
            breaks.Add($"{name}: was '{was.Declaration}' and is '{now.Declaration}'");

        foreach (var gone in was.Bases.Except(now.Bases))
            breaks.Add($"{name}: no longer a {gone}");
        if (isInterface && pluginsImplement)
        {
            foreach (var added in now.Bases.Except(was.Bases))
                breaks.Add($"{name}: plugins implement it, and it now also asks for {added}");
        }

        foreach (var (member, before) in was.Members)
        {
            if (!now.Members.TryGetValue(member, out var after))
                breaks.Add($"{name}: removed or changed: {member}");
            else if (after == Overriding.Must && before != Overriding.Must)
                breaks.Add($"{name}: now has to be implemented: {member}");
            else if (after == Overriding.No && before != Overriding.No)
                breaks.Add($"{name}: can no longer be overridden: {member}");
        }

        foreach (var (member, added) in now.Members)
        {
            if (was.Members.ContainsKey(member) || added != Overriding.Must) continue;

            if (isInterface && pluginsImplement)
                breaks.Add($"{name}: plugins implement it, and it gained a member without a default implementation: "
                    + member);
            else if (!isInterface)
                breaks.Add($"{name}: gained a member a subclass has to implement: {member}");
        }
    }
}
