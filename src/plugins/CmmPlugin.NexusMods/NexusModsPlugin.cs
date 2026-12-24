using System.IO;
using CatModManager.PluginSdk;

namespace CmmPlugin.NexusMods;

public class NexusModsPlugin : ICmmPlugin
{
    public string Id          => "nexus-mods";
    public string DisplayName => "Nexus Mods Integration";
    public string Version     => typeof(NexusModsPlugin).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    public string Author      => "CMM";

    internal const string ActionSection = "nexus";

    public void Initialize(IPluginContext ctx)
    {
        var folder = Path.Combine(ctx.AppDataPath, "plugins", "nexusmods");
        Directory.CreateDirectory(folder);

        var database = new NexusDatabase(folder);
        var api      = new NexusApiService(database, ctx.Log);
        var tracking = new NexusModTrackingService(database);
        var source   = new NexusDownloadSource(api, tracking, ctx.Log, ctx.State.ShowStatus, () => new NexusStatusView(api));

        ctx.Ui.RegisterDownloadSource(source);
        ctx.Downloads.Completed += item => TrackDownload(tracking, item);

        ctx.State.ModInstalled += (IModInfo mod, string sourcePath) =>
        {
            if (tracking.GetEntryBySourcePath(sourcePath) is { } entry)
                tracking.Track(mod.ModRootPath, entry.ModId, entry.FileId,
                    entry.Version, entry.GameDomain, entry.SourceArchivePath);
        };

        ctx.Ui.RegisterInspectorTab(new NexusAccountTab(source));
        ctx.Ui.RegisterInspectorSection(new Tabs.NexusModInfoSection(tracking, api, ctx.State, ctx.Log));
        ctx.Ui.RegisterSidebarAction(new NexusBrowseSidebarAction(api, ctx.State, ctx.Downloads));
        ctx.Ui.RegisterModAction(new NexusCheckUpdateAction(tracking, api, ctx.Log));
        ctx.Ui.RegisterModAction(new NexusOpenPageAction(tracking, ctx.Log));
        ctx.Ui.RegisterModAction(new NexusReinstallAction(tracking, source, ctx.Downloads, ctx.State, ctx.Log));

        _ = NexusOldDownloads.AdoptOnceAsync(database.Path, ctx.Downloads, ctx.Settings, ctx.Log);

        ctx.Log.Log($"[{DisplayName}] Initialized — Nexus Mods integration ready.");
    }

    internal static void TrackDownload(NexusModTrackingService tracking, DownloadItem item)
    {
        if (item.Source != NexusDownloadSource.SourceId || item.FilePath is not { } path ||
            !NexusReference.TryMod(item.Reference, out var domain, out var modId, out var fileId)) return;

        tracking.Track(path, modId, fileId, item.Version ?? "", domain, sourceArchivePath: path);
    }
}
