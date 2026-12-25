using System;
using System.Collections.Generic;
using System.Linq;

namespace CatModManager.Core.Plugins;

/// <summary>A plugin in development, loaded from where its project builds it.</summary>
/// <param name="Stamp">Differs once the DLL is built again.</param>
public sealed record DevelopmentPlugin(string Id, string Dll, string Stamp);

/// <summary>Why a plugin that is installed does not load.</summary>
public enum PluginSkip
{
    TurnedOff,
    Died,
    FilesMissing,
    NoPlugins,
    ReplacedByDevelopment,
    WaitsForUnmount,
    Failed,
    Incompatible,
}

/// <summary>What the plan of a start is made from.</summary>
/// <param name="Mounted">The plugins loaded when what stands was mounted, or null when not known.</param>
/// <param name="Loading">What was being loaded when CMM last died, by id: a version, or a stamp.</param>
/// <param name="HasFiles">Whether the folder of a version of a plugin holds it.</param>
/// <param name="Copies">The ids there is a copy of data for, whole or not.</param>
public sealed record StartFacts(
    IReadOnlyList<PluginRecord> Records,
    bool SomethingMounted,
    IReadOnlyDictionary<string, string>? Mounted,
    IReadOnlyDictionary<string, string> Loading,
    IReadOnlyList<DevelopmentPlugin> Development,
    Func<string, string, bool> HasFiles,
    bool NoPlugins,
    IReadOnlyCollection<string> Copies);

public abstract record PluginChange(string Id);

/// <summary>Takes away the mark of a loading that never ended, keeping what it says in the record.</summary>
public sealed record ForgetLoading(string Id, PluginRecord? Record) : PluginChange(Id);

public sealed record PutDataBack(PluginRecord Record) : PluginChange(Record.Id);

public sealed record RemovePlugin(PluginRecord Record) : PluginChange(Record.Id);

public sealed record PruneVersions(string Id, IReadOnlyList<string> Keep) : PluginChange(Id);

public sealed record CopyPluginData(string Id) : PluginChange(Id);

/// <summary>Deletes a copy of data that no update nor put back is going to read.</summary>
public sealed record DropPluginCopy(string Id) : PluginChange(Id);

/// <summary>Whether one plugin loads, and which version.</summary>
/// <param name="Version">The version to load, or the one that is skipped.</param>
public sealed record PluginDecision(string Id, string Version, PluginSkip? Skip, DevelopmentPlugin? Development = null);

/// <summary>What a start does to the disk, in order, and then loads.</summary>
public sealed record PluginStartPlan(IReadOnlyList<PluginChange> Changes, IReadOnlyList<PluginDecision> Plugins)
{
    public const string DiedReason = "CMM closed while loading it";

    public static PluginStartPlan Of(StartFacts facts)
    {
        var changes = new List<PluginChange>();
        var records = facts.Records.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        var development = facts.Development.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
        var diedInDevelopment = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (id, version) in facts.Loading)
        {
            if (development.TryGetValue(id, out var dev) && version == dev.Stamp)
            {
                diedInDevelopment.Add(id);
                continue;
            }

            PluginRecord? record = null;
            if (!development.ContainsKey(id) && records.TryGetValue(id, out var held))
            {
                record = held.IsUpdating && held.Version == version
                    ? held with { PutBack = true, FailedVersion = version, FailedReason = DiedReason }
                    : held with { Died = version };
                records[id] = record;
            }
            changes.Add(new ForgetLoading(id, record));
        }

        if (!facts.SomethingMounted)
        {
            foreach (var id in facts.Copies)
                if (!records.TryGetValue(id, out var owner) || !(owner.IsUpdating || owner.PutBack))
                    changes.Add(new DropPluginCopy(id));

            foreach (var record in records.Values.OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (record.Removal != PluginRemoval.None)
                {
                    changes.Add(new RemovePlugin(record));
                    records.Remove(record.Id);
                    continue;
                }

                var after = record;
                if (record.PutBack)
                {
                    changes.Add(new PutDataBack(record));
                    after = PutBack(record);
                    records[record.Id] = after;
                }

                changes.Add(new PruneVersions(after.Id,
                    new[] { after.Version, after.Proven }.OfType<string>().Distinct().ToList()));

                if (after is { Off: false, IsUpdating: true } && after.Died != after.Version
                    && !facts.NoPlugins && !development.ContainsKey(after.Id))
                    changes.Add(new CopyPluginData(after.Id));
            }
        }

        var plugins = new List<PluginDecision>();
        foreach (var record in records.Values.OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase))
            plugins.Add(Decide(record, facts, development.ContainsKey(record.Id)));

        foreach (var dev in facts.Development)
        {
            var skip = facts.NoPlugins ? PluginSkip.NoPlugins
                : diedInDevelopment.Contains(dev.Id) ? PluginSkip.Died
                : (PluginSkip?)null;
            plugins.Add(new PluginDecision(dev.Id, "", skip, dev));
        }

        return new PluginStartPlan(changes, plugins);
    }

    /// <summary>The record once the data copied before its update is back.</summary>
    public static PluginRecord PutBack(PluginRecord record) => record with
    {
        PutBack = false,
        Version = record.Version == record.FailedVersion && record.Proven != null ? record.Proven : record.Version,
    };

    private static PluginDecision Decide(PluginRecord record, StartFacts facts, bool inDevelopment)
    {
        var version = record.Version;
        PluginDecision Skipped(PluginSkip why) => new(record.Id, version, why);

        if (inDevelopment) return Skipped(PluginSkip.ReplacedByDevelopment);
        if (facts.NoPlugins) return Skipped(PluginSkip.NoPlugins);

        if (facts.SomethingMounted && facts.Mounted != null)
        {
            if (!facts.Mounted.TryGetValue(record.Id, out var mounted))
                return Skipped(record.Off ? PluginSkip.TurnedOff : PluginSkip.WaitsForUnmount);
            version = mounted;
        }
        else
        {
            if (record.Off) return Skipped(PluginSkip.TurnedOff);
            if (facts.SomethingMounted && (record.IsUpdating || record.PutBack))
                return Skipped(PluginSkip.WaitsForUnmount);
        }

        if (record.Died == version) return Skipped(PluginSkip.Died);
        return facts.HasFiles(record.Id, version)
            ? new PluginDecision(record.Id, version, null)
            : Skipped(PluginSkip.FilesMissing);
    }
}
