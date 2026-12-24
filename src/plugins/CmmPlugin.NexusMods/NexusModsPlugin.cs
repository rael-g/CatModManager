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
        var installed = new NexusInstalled(ctx.Origins);
        var source   = new NexusDownloadSource(api, installed, () => ctx.State.Games, ctx.Log, ctx.State.ShowStatus,
            () => new NexusStatusView(api));

        ctx.Ui.RegisterDownloadSource(source);
        ctx.Ui.RegisterInspectorSection(new Tabs.NexusModInfoSection(installed, api, ctx.State, ctx.Log));
        ctx.Ui.RegisterSidebarAction(new NexusBrowseSidebarAction(api, ctx.State, ctx.Downloads));
        ctx.Ui.RegisterModAction(new NexusCheckUpdateAction(installed, api, ctx.Log));
        ctx.Ui.RegisterModAction(new NexusOpenPageAction(installed, ctx.Log));
        ctx.Ui.RegisterModAction(new NexusReinstallAction(installed, ctx.Downloads, ctx.State, ctx.Log));

        _ = NexusOldDownloads.AdoptOnceAsync(database.Path, ctx.Downloads, ctx.Settings, ctx.Log);
        _ = NexusOldTracks.AdoptOnceAsync(database.Path, ctx.Origins, ctx.Settings, ctx.Log);

        ctx.Log.Log($"[{DisplayName}] Initialized — Nexus Mods integration ready.");
    }
}
