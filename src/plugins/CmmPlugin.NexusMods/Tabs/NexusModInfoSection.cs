using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
    private readonly IPluginLogger           _log;

    private CancellationTokenSource? _inFlight;

    public NexusModInfoSection(NexusModTrackingService tracking, NexusApiService api, IPluginLogger log)
    {
        _tracking = tracking;
        _api      = api;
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

    private static void Show(StackPanel into, NexusModPageInfo details, string gameDomain, IPluginLogger log)
    {
        into.Children.Clear();

        if (!string.IsNullOrWhiteSpace(details.PictureUrl))
            into.Children.Add(new CmmRemoteImage(details.PictureUrl)
            {
                Height              = 130,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            });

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

        into.Children.Add(CmmControls.Link("View on Nexus →",
            () => NexusPage.Open(gameDomain, details.ModId, log)));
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
    /// The mods this one needs. Whether each is installed is deliberately not claimed here — the
    /// list is what the author declared, and saying "missing" would need the cross-reference this
    /// section does not do.
    /// </summary>
    private static Control Requirements(IReadOnlyList<NexusModRequirement> requirements,
                                        string gameDomain, IPluginLogger log)
    {
        var list = new StackPanel { Spacing = 3 };

        foreach (var requirement in requirements)
        {
            string name = string.IsNullOrWhiteSpace(requirement.ModName)
                ? requirement.Url
                : requirement.ModName;

            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            line.Children.Add(new TextBlock { Text = "•", FontSize = 12, Opacity = 0.5 });
            line.Children.Add(PageOf(requirement, gameDomain) is { } url
                ? CmmControls.Link(name, () => NexusPage.Open(url, log))
                : new TextBlock { Text = name, FontSize = 12, TextWrapping = TextWrapping.Wrap });

            if (!string.IsNullOrWhiteSpace(requirement.Notes))
                line.Children.Add(new TextBlock
                {
                    Text       = requirement.Notes,
                    FontSize   = 10,
                    Opacity    = 0.6,
                    VerticalAlignment = VerticalAlignment.Center,
                });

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
