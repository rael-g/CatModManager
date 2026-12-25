using System;
using System.Collections.Generic;
using System.Linq;

namespace CatModManager.Core.Plugins;

public enum PluginState
{
    Loaded,
    OnNextStart,
    AfterUnmounting,
    TurnedOff,
    NotLoaded,
    Development,
    NotInstalledByCmm,
}

[Flags]
public enum PluginOperations
{
    None = 0,
    TurnOn = 1,
    TurnOff = 2,
    Uninstall = 4,
    TryAgain = 8,
    Install = 16,
}

/// <summary>One plugin as the list of the installed ones shows it.</summary>
/// <param name="Id">The id of the plugin, or the folder of one CMM did not install.</param>
/// <param name="Version">The one loaded, or else the one that loads next.</param>
/// <param name="State">
/// <see cref="PluginState.OnNextStart"/> and <see cref="PluginState.AfterUnmounting"/> say that what was
/// asked has not taken effect yet.
/// </param>
/// <param name="Reason">Why it is not loaded, what is to happen to it, or that an update failed.</param>
/// <param name="Owners">Who its source says owns it, or null for a file.</param>
public sealed record PluginListing(
    string Id, string Name, string Version, string Author, PluginState State, string? Reason,
    PluginOperations Operations, IReadOnlyList<string>? Owners = null);

/// <summary>What the list is made from.</summary>
/// <param name="Describe">What the DLL at a version of an installed plugin declares, if it can be read.</param>
public sealed record ListFacts(
    IReadOnlyList<PluginRecord> Records,
    IReadOnlyCollection<SessionPlugin> Loaded,
    IReadOnlyCollection<SkippedPlugin> Skipped,
    IReadOnlyList<DevelopmentPlugin> Development,
    IReadOnlyList<string> NotInstalledByCmm,
    bool SomethingMounted,
    Func<string, string, PluginAssemblyMetadata?> Describe);

public static class PluginList
{
    public static IReadOnlyList<PluginListing> Of(ListFacts facts)
    {
        var list = facts.Records.Select(record => Installed(record, facts)).ToList();

        foreach (var dev in facts.Development)
        {
            var skipped = facts.Skipped.FirstOrDefault(s => s.Development && Same(s.Id, dev.Id));
            var loaded = facts.Loaded.FirstOrDefault(p => p.Development && Same(p.Id, dev.Id));
            var metadata = facts.Describe(dev.Id, "");
            list.Add(new PluginListing(
                dev.Id, metadata?.Name ?? dev.Id, loaded?.Version ?? metadata?.Version ?? "", metadata?.Author ?? "",
                loaded != null ? PluginState.Development : PluginState.NotLoaded, skipped?.Reason,
                skipped?.Why == PluginSkip.Died ? PluginOperations.TryAgain : PluginOperations.None));
        }

        list.AddRange(facts.NotInstalledByCmm.Select(folder => new PluginListing(
            folder, folder, "", "", PluginState.NotInstalledByCmm, null, PluginOperations.Install)));

        return list.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private static PluginListing Installed(PluginRecord record, ListFacts facts)
    {
        var loaded = facts.Loaded.FirstOrDefault(p => !p.Development && Same(p.Id, record.Id));
        var skipped = facts.Skipped.FirstOrDefault(s => !s.Development && Same(s.Id, record.Id));
        var pending = facts.SomethingMounted ? PluginState.AfterUnmounting : PluginState.OnNextStart;
        var operations = PluginOperations.Uninstall | (record.Off ? PluginOperations.TurnOn : PluginOperations.TurnOff);

        PluginListing As(PluginState state, string? reason, string? version = null)
        {
            version ??= record.Version;
            var metadata = facts.Describe(record.Id, version);
            return new PluginListing(record.Id, metadata?.Name ?? record.Id, version, metadata?.Author ?? "",
                state, reason, operations, record.Owners);
        }

        if (record.Removal != PluginRemoval.None)
        {
            operations = PluginOperations.None;
            return As(pending, record.Removal == PluginRemoval.DeleteData ? "Uninstalls, with its data" : "Uninstalls",
                loaded?.Version);
        }

        if (facts.Development.Any(d => Same(d.Id, record.Id)))
            return As(PluginState.NotLoaded, "The one in development with this id is loaded");

        var failedUpdate = record.FailedVersion == null
            ? null
            : $"Version {record.FailedVersion} did not load: {record.FailedReason}";

        if (loaded != null)
        {
            if (record.Off) return As(pending, "Turns off", loaded.Version);
            return loaded.Version != record.Version
                ? As(pending, failedUpdate ?? $"Replaces version {loaded.Version}")
                : As(PluginState.Loaded, failedUpdate);
        }

        if (record.Off) return As(PluginState.TurnedOff, null);

        if (record.Died == record.Version)
        {
            operations |= PluginOperations.TryAgain;
            return As(PluginState.NotLoaded, PluginStartPlan.DiedReason);
        }

        if (skipped is
            { Why: PluginSkip.Failed or PluginSkip.Incompatible or PluginSkip.FilesMissing or PluginSkip.NoPlugins }
            && skipped.Version == record.Version)
            return As(PluginState.NotLoaded, skipped.Reason);

        return As(pending, failedUpdate);
    }
}
