using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CatModManager.PluginSdk;
using CatModManager.Theme;

namespace CmmPlugin.NexusMods.Tabs;

/// <summary>
/// What the mod's Nexus page says about it, inside the INFO tab: the author, the picture, and the
/// mods it requires.
///
/// Only for a mod that came from Nexus — one installed from a folder has no page, and the section
/// stays away rather than showing a row of blanks.
/// </summary>
public class NexusModInfoSection : IInspectorSection
{
    private readonly NexusModTrackingService _tracking;
    private readonly NexusApiService         _api;
    private readonly IModManagerState        _state;
    private readonly IPluginLogger           _log;

    private CancellationTokenSource? _inFlight;

    public NexusModInfoSection(NexusModTrackingService tracking, NexusApiService api,
                               IModManagerState state, IPluginLogger log)
    {
        _tracking = tracking;
        _api      = api;
        _state    = state;
        _log      = log;
    }

    public string SectionId => "nexus.modinfo";
    public string TabId     => "cmm.info";
    public int    Order     => 10;

    public bool IsVisible(IModInfo? selectedMod) =>
        selectedMod != null && _tracking.GetEntry(selectedMod.ModRootPath) != null;

    /// <summary>
    /// The block, empty, with the page's answer filled in when it arrives. The panel is returned
    /// before the request is made: the inspector is rebuilt on every selection change, and waiting
    /// on the network there would stall the change itself.
    /// </summary>
    public object CreateView(IModInfo? mod)
    {
        var panel = new StackPanel { Spacing = 8 };

        var entry = mod == null ? null : _tracking.GetEntry(mod.ModRootPath);
        if (entry == null) return panel;

        _inFlight?.Cancel();
        _inFlight = new CancellationTokenSource();

        _ = LoadAsync(panel, entry, _inFlight.Token);
        return panel;
    }

    private async Task LoadAsync(StackPanel into, NexusTrackEntry entry, CancellationToken ct)
    {
        try
        {
            int gameId = await _api.GetGameIdAsync(entry.GameDomain, ct);
            if (gameId == 0) return;

            var details = await _api.GetModPageInfoAsync(gameId, entry.ModId, ct);
            if (details == null || ct.IsCancellationRequested) return;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested) return;
                Show(into, details, entry.GameDomain, _log);
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _log.LogError($"[NexusMods] Could not read mod {entry.ModId} from Nexus", ex);
        }
    }

    private void Show(StackPanel into, NexusModPageInfo details, string gameDomain, IPluginLogger log)
    {
        into.Children.Clear();

        if (!string.IsNullOrWhiteSpace(details.PictureUrl))
            into.Children.Add(new CmmRemoteImage(details.PictureUrl)
            {
                Height              = 130,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            });

        into.Children.Add(CmmControls.Link("View on Nexus →",
            () => NexusPage.Open(gameDomain, details.ModId, log)));

        if (!string.IsNullOrWhiteSpace(details.Summary))
            into.Children.Add(new TextBlock
            {
                Text         = details.Summary,
                FontSize     = 12,
                TextWrapping = TextWrapping.Wrap,
            });

        if (!string.IsNullOrWhiteSpace(details.Author))
            into.Children.Add(Field("AUTHOR", details.Author));

        if (details.Requirements.Count > 0)
            into.Children.Add(Requirements(details.Requirements, gameDomain, log));
    }

    private static Control Field(string label, string value) => new StackPanel
    {
        Spacing  = 4,
        Children =
        {
            new TextBlock { Text = label, Classes = { "inspector-field-label" } },
            new TextBlock { Text = value, FontSize = 12, TextWrapping = TextWrapping.Wrap },
        }
    };

    /// <summary>
    /// The mods this one needs, each marked with what CMM has of it. Only what it is called and
    /// whether it is there: the minimum version and the difference between required and merely
    /// advised live in the author's prose, and a claim about either would be invention.
    /// </summary>
    private Control Requirements(IReadOnlyList<NexusModRequirement> requirements,
                                 string gameDomain, IPluginLogger log)
    {
        var list = new StackPanel { Spacing = 3 };

        foreach (var requirement in requirements)
        {
            string name = string.IsNullOrWhiteSpace(requirement.ModName)
                ? requirement.Url
                : requirement.ModName;

            var said = new StackPanel { Spacing = 1 };
            said.Children.Add(PageOf(requirement, gameDomain) is { } url
                ? CmmControls.Link(name, () => NexusPage.Open(url, log))
                : new TextBlock { Text = name, FontSize = 12, TextWrapping = TextWrapping.Wrap });

            if (!string.IsNullOrWhiteSpace(requirement.Notes))
                said.Children.Add(new TextBlock
                {
                    Text         = requirement.Notes,
                    FontSize     = 10,
                    Opacity      = 0.6,
                    TextWrapping = TextWrapping.Wrap,
                });

            var line = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                Margin            = new Thickness(0, 0, 0, 2),
            };

            var bullet = new TextBlock { Text = "•", FontSize = 12, Opacity = 0.5, Margin = new Thickness(0, 0, 6, 0) };
            Grid.SetColumn(bullet, 0);
            Grid.SetColumn(said, 1);
            line.Children.Add(bullet);
            line.Children.Add(said);

            if (Mark(StateOf(requirement)) is { } mark)
            {
                mark.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(mark, 2);
                line.Children.Add(mark);
            }

            list.Children.Add(line);
        }

        return new StackPanel
        {
            Spacing  = 4,
            Children =
            {
                new TextBlock { Text = "REQUIRES", Classes = { "inspector-field-label" } },
                list,
            }
        };
    }

    /// <summary>What CMM has of a required mod.</summary>
    internal enum RequirementState
    {
        /// <summary>Installed and enabled. Says nothing, so the eye goes to the ones that do.</summary>
        Present,

        /// <summary>Installed, but not in the profile that is open — it will not be there in game.</summary>
        Disabled,

        /// <summary>Not found.</summary>
        Missing,

        /// <summary>
        /// Not something CMM can look for: a requirement hosted off Nexus carries no mod id, and
        /// nothing here knows what installing it would have looked like.
        /// </summary>
        Unknown,
    }

    /// <summary>
    /// Whether a requirement is here, read through the download record that ties a Nexus mod id to a
    /// folder.
    ///
    /// It over-reports missing, and that is the accepted cost: a mod fetched through the browser and
    /// installed by hand has no such record, so it reads as absent while sitting on disk. The mark
    /// blocks nothing, so warning too often is cheap and warning too rarely would not be.
    /// </summary>
    internal RequirementState StateOf(NexusModRequirement requirement)
    {
        if (requirement.ExternalRequirement || !int.TryParse(requirement.ModId, out int modId))
            return RequirementState.Unknown;

        var entry = _tracking.GetEntryByModId(modId);
        if (entry == null || string.IsNullOrEmpty(entry.ModFolderPath)) return RequirementState.Missing;

        bool enabled = _state.ActiveMods.Any(m =>
            string.Equals(m.ModRootPath, entry.ModFolderPath, StringComparison.OrdinalIgnoreCase));

        if (enabled) return RequirementState.Present;

        return System.IO.Directory.Exists(entry.ModFolderPath)
            ? RequirementState.Disabled
            : RequirementState.Missing;
    }

    private static Control? Mark(RequirementState state) => state switch
    {
        RequirementState.Missing => new TextBlock
        {
            Text              = "missing",
            FontSize          = 10,
            FontWeight        = FontWeight.SemiBold,
            Foreground        = CmmPalette.Brushes.StatusDanger,
            VerticalAlignment = VerticalAlignment.Top,
        },
        RequirementState.Disabled => new TextBlock
        {
            Text              = "disabled",
            FontSize          = 10,
            FontWeight        = FontWeight.SemiBold,
            Foreground        = CmmPalette.Brushes.StatusWarning,
            VerticalAlignment = VerticalAlignment.Top,
        },
        _ => null,
    };

    /// <summary>
    /// Where a requirement can be read about, or null when it says nowhere. One hosted elsewhere
    /// carries its own address; one on Nexus carries only an id, and is assumed to be for the same
    /// game as the mod that asked for it.
    /// </summary>
    private static string? PageOf(NexusModRequirement requirement, string gameDomain)
    {
        if (requirement.ExternalRequirement)
            return string.IsNullOrWhiteSpace(requirement.Url) ? null : requirement.Url;

        return string.IsNullOrWhiteSpace(requirement.ModId)
            ? null
            : $"https://www.nexusmods.com/{gameDomain}/mods/{requirement.ModId}";
    }
}
