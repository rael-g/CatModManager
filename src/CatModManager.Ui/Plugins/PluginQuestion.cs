using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Plugins;

namespace CatModManager.Ui.Plugins;

/// <summary>What is asked before any plugin is installed or updated.</summary>
public sealed record PluginQuestion(string Title, IReadOnlyList<PluginQuestion.Plugin> Plugins, string Confirm)
{
    public const string Powers = "A plugin can do anything you can do on this computer.";

    public sealed record Plugin(string Name, IReadOnlyList<string> Lines);

    /// <param name="DataTooLarge">The data folder is too large to be copied before the update.</param>
    /// <param name="Installed">The record of the plugin, when it is already installed.</param>
    public sealed record FromNuGet(
        string Id, string Name, string Version, IReadOnlyList<string> Owners, bool DataTooLarge = false,
        PluginRecord? Installed = null)
    {
        internal bool ReplacesAFile => Installed is { Owners: null };
    }

    public static string Publisher(IReadOnlyList<string> owners) =>
        CmmPublisher.Owns(owners) ? "By the CMM authors"
        : owners.Count > 0 ? "Published by " + string.Join(", ", owners)
        : "nuget.org does not say who publishes it";

    /// <summary>The line with the id that goes under a name which is not it.</summary>
    private static List<string> IdUnder(string name, string id) => name == id ? [] : [id];

    public static PluginQuestion Published(IReadOnlyList<FromNuGet> plugins, bool update)
    {
        var verb = !update ? "Install" : plugins.All(p => p.ReplacesAFile) ? "Replace" : "Update";
        var what = plugins.Count == 1 ? plugins[0].Name : $"{plugins.Count} plugins";
        return new PluginQuestion($"{verb} {what}?", plugins.Select(plugin =>
        {
            var lines = IdUnder(plugin.Name, plugin.Id);
            lines.Add($"Version {plugin.Version}, from nuget.org");
            lines.Add(Publisher(plugin.Owners));
            if (plugin.ReplacesAFile) lines.Add("The installed one came from a file.");
            else if (plugin.Installed?.Owners is { } before
                     && !before.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(plugin.Owners))
                lines.Add(before.Count == 0
                    ? "nuget.org did not say who published the installed one."
                    : $"The installed one was published by {(CmmPublisher.Owns(before) ? "the CMM authors" : string.Join(", ", before))}.");
            if (plugin.DataTooLarge)
                lines.Add("Its data is over 200 MB, so it is not copied before the update and cannot be put back "
                          + "if the new version fails.");
            return new Plugin(plugin.Name, lines);
        }).ToList(), verb);
    }

    public static PluginQuestion Local(PluginAssemblyMetadata plugin, string from) => new(
        $"Install {plugin.Name}?",
        [
            new Plugin(plugin.Name,
            [
                .. IdUnder(plugin.Name, plugin.Id),
                $"Version {plugin.Version}, from {from}",
                plugin.Author.Length > 0
                    ? $"It says its author is \"{plugin.Author}\". Nothing checks that."
                    : "It names no author.",
            ]),
        ],
        "Install");
}
