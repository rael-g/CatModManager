using System.Collections.Generic;
using CatModManager.Core.Plugins;
using CatModManager.Core.Plugins.Feed;
using CatModManager.Ui.Plugins;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CatModManager.Ui.ViewModels;

/// <summary>One line of the installed list.</summary>
public sealed partial class InstalledPluginRow : ObservableObject
{
    public InstalledPluginRow(PluginListing plugin, PluginRecord? record, string contributions)
    {
        Plugin = plugin;
        Record = record;
        Contributions = contributions;
    }

    public PluginListing Plugin { get; }

    /// <summary>Null for a plugin in development or a folder CMM did not install.</summary>
    public PluginRecord? Record { get; }

    public string Id => Plugin.Id;
    public string Name => Plugin.Name;
    public string Version => Plugin.Version;
    public string Contributions { get; }

    public string By =>
        Record?.Owners is { } owners ? PluginQuestion.Publisher(owners)
        : Plugin.Author.Length == 0 ? ""
        : $"Says it is by {Plugin.Author}";

    public string State
    {
        get
        {
            var state = Plugin.State switch
            {
                PluginState.Loaded          => "Loaded",
                PluginState.OnNextStart     => "On the next start",
                PluginState.AfterUnmounting => "After unmounting and restarting",
                PluginState.TurnedOff       => "Turned off",
                PluginState.NotLoaded       => "Not loaded",
                PluginState.Development     => "In development",
                _                           => "Not installed by CMM",
            };
            return Plugin.Reason is { } reason ? $"{state}: {reason}" : state;
        }
    }

    public bool Failed => Plugin.State == PluginState.NotLoaded;

    /// <summary>What nuget.org says against the installed version.</summary>
    [ObservableProperty] private string _warning = "";

    [ObservableProperty] private string _note = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUpdate), nameof(UpdateLabel))]
    private FeedVersion? _update;

    public bool CanUpdate => Update != null;
    public string UpdateLabel => $"Update to {Update?.Version}";

    public bool CanTurnOn => Plugin.Operations.HasFlag(PluginOperations.TurnOn);
    public bool CanTurnOff => Plugin.Operations.HasFlag(PluginOperations.TurnOff);
    public bool CanUninstall => Plugin.Operations.HasFlag(PluginOperations.Uninstall);
    public bool CanTryAgain => Plugin.Operations.HasFlag(PluginOperations.TryAgain);
    public bool CanInstall => Plugin.Operations.HasFlag(PluginOperations.Install);
}

/// <summary>One result of the search.</summary>
public sealed partial class FoundPluginRow(FeedPlugin plugin) : ObservableObject
{
    public FeedPlugin Plugin { get; } = plugin;

    public string Id => Plugin.Id;
    public string Name => Plugin.Name;
    public string IdBeneath => Name == Id ? "" : Id;
    public string By => PluginQuestion.Publisher(Plugin.Owners);
    public string Claim => Plugin.Authors.Count > 0 ? $"Says it is by {string.Join(", ", Plugin.Authors)}" : "";
    public string Description => Plugin.Description;
    public string Downloads => Plugin.Downloads == 1 ? "1 download" : $"{Plugin.Downloads} downloads";

    [ObservableProperty] private string _version = plugin.Version;

    /// <summary>Whether it works here, and why not.</summary>
    [ObservableProperty] private string _fit = "Checking…";

    [ObservableProperty] private bool _unfit;

    [ObservableProperty] private string _warning = "";

    /// <summary>Null while there is nothing to install.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstall), nameof(ActionLabel))]
    private FeedVersion? _offered;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionLabel))]
    private bool _isUpdate;

    /// <summary>What is installed came from a file, and this would take its place.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionLabel))]
    private bool _replacesAFile;

    public bool CanInstall => Offered != null;
    public string ActionLabel => ReplacesAFile ? "Replace" : IsUpdate ? "Update" : "Install";
}

/// <summary>What nuget.org holds against a version, in words.</summary>
internal static class PluginWarnings
{
    public static string Of(FeedVersion? version) =>
        string.Join(' ', Parts(version));

    private static IEnumerable<string> Parts(FeedVersion? version)
    {
        if (version == null) yield break;
        if (version.Vulnerabilities.Count > 0) yield return $"Version {version.Version} has a known vulnerability.";
        if (version.Deprecation != null) yield return $"Deprecated by its owner. {version.Deprecation}".TrimEnd();
    }
}
