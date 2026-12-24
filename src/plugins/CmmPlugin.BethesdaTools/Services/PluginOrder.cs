using System;
using System.Collections.Generic;
using System.Linq;

namespace CmmPlugin.BethesdaTools.Services;

public sealed record PluginState(string Name, bool Enabled);

/// <summary>
/// The order and state of the plugins of a profile. An order may name plugins that are not installed:
/// they keep their place and state until they return.
/// </summary>
public static class PluginOrder
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public static bool IsMaster(string name) => name.EndsWith(".esm", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The order with every installed plugin it does not name, enabled: masters after the last
    /// master, the rest at the end. Nothing already in it moves.
    /// </summary>
    public static List<PluginState> Merge(IReadOnlyList<PluginState> order, IReadOnlySet<string> installed)
    {
        var merged = order.DistinctBy(p => p.Name, Names).ToList();
        var named  = merged.Select(p => p.Name).ToHashSet(Names);
        var added  = installed.Where(n => !named.Contains(n)).Order(Names).ToList();

        int afterLastMaster = merged.FindLastIndex(p => IsMaster(p.Name)) + 1;
        foreach (var name in added.Where(IsMaster)) merged.Insert(afterLastMaster++, new PluginState(name, true));
        merged.AddRange(added.Where(n => !IsMaster(n)).Select(n => new PluginState(n, true)));

        return merged;
    }

    /// <summary>
    /// The order as plugins.txt now has it. An empty order takes the whole file; otherwise a file that
    /// names none of its plugins changes nothing.
    /// </summary>
    /// <param name="listed">
    /// The plugins that were installed when the file was last written. In the format that lists only
    /// enabled plugins, one of these that is no longer there was disabled.
    /// </param>
    public static List<PluginState> ReadBack(
        IReadOnlyList<PluginState> order, IReadOnlyList<PluginState> file, bool starFormat,
        IReadOnlyCollection<string> listed)
    {
        var inFile = file.DistinctBy(p => p.Name, Names).ToList();
        if (order.Count == 0) return inFile;

        var known  = order.Select(p => p.Name).ToHashSet(Names);
        if (!inFile.Any(p => known.Contains(p.Name))) return order.ToList();

        var present = inFile.Select(p => p.Name).ToHashSet(Names);
        var wasListed = listed.ToHashSet(Names);
        var kept = order.Select(p => !starFormat && !present.Contains(p.Name) && wasListed.Contains(p.Name)
            ? p with { Enabled = false }
            : p).ToList();

        var result = Arrange(kept, inFile.Where(p => known.Contains(p.Name)).ToList());

        for (int i = 0; i < inFile.Count; i++)
        {
            if (known.Contains(inFile[i].Name)) continue;

            int at = i > 0
                ? IndexOf(result, inFile[i - 1].Name) + 1
                : IndexOf(result, inFile.First(p => known.Contains(p.Name)).Name);
            result.Insert(at, inFile[i]);
        }

        return result;
    }

    /// <summary>
    /// The order with the plugins of <paramref name="arranged"/> in its sequence and state, in the
    /// places they held between them. The others stay where they are.
    /// </summary>
    public static List<PluginState> Arrange(IReadOnlyList<PluginState> order, IReadOnlyList<PluginState> arranged)
    {
        var places = order.Select(p => p.Name).ToHashSet(Names);
        var moving = arranged.Where(p => places.Contains(p.Name)).ToList();
        var moved  = moving.Select(p => p.Name).ToHashSet(Names);
        int next   = 0;

        return order.Select(p => moved.Contains(p.Name) ? moving[next++] : p).ToList();
    }

    /// <summary>
    /// The lines to write, with the plugins of <paramref name="names"/> as <paramref name="file"/> has
    /// them: same state, after the plugin they followed or else before the one they preceded.
    /// </summary>
    public static List<PluginState> Keep(
        IReadOnlyList<PluginState> written, IReadOnlyList<PluginState> file, IReadOnlySet<string> names)
    {
        var lines = written.Where(p => !names.Contains(p.Name)).ToList();
        var before = file.DistinctBy(p => p.Name, Names).ToList();

        for (int i = 0; i < before.Count; i++)
        {
            if (names.Contains(before[i].Name)) lines.Insert(PlaceFor(lines, before, i), before[i]);
        }

        return lines;
    }

    private static int PlaceFor(List<PluginState> lines, List<PluginState> file, int index)
    {
        if (index == 0) return 0;

        for (int i = index - 1; i >= 0; i--)
            if (IndexOf(lines, file[i].Name) is >= 0 and var previous) return previous + 1;

        for (int i = index + 1; i < file.Count; i++)
            if (IndexOf(lines, file[i].Name) is >= 0 and var next) return next;

        return lines.Count;
    }

    private static int IndexOf(List<PluginState> order, string name) =>
        order.FindIndex(p => Names.Equals(p.Name, name));
}
