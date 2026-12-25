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
    public sealed record FromNuGet(string Name, string Version, IReadOnlyList<string> Owners, bool DataTooLarge = false);

    public static string Publisher(IReadOnlyList<string> owners) =>
        CmmPublisher.Owns(owners) ? "By the CMM authors"
        : owners.Count > 0 ? "Published by " + string.Join(", ", owners)
        : "nuget.org does not say who publishes it";

    public static PluginQuestion Published(IReadOnlyList<FromNuGet> plugins, bool update)
    {
        var verb = update ? "Update" : "Install";
        var what = plugins.Count == 1 ? plugins[0].Name : $"{plugins.Count} plugins";
        return new PluginQuestion($"{verb} {what}?", plugins.Select(plugin =>
        {
            var lines = new List<string> { $"Version {plugin.Version}, from nuget.org", Publisher(plugin.Owners) };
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
                $"Version {plugin.Version}, from {from}",
                plugin.Author.Length > 0
                    ? $"It says its author is \"{plugin.Author}\". Nothing checks that."
                    : "It names no author.",
            ]),
        ],
        "Install");
}
