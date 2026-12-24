using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;
using CmmPlugin.BethesdaTools.Models;

namespace CmmPlugin.BethesdaTools.Services;

/// <summary>A plugins.txt, how it is written and the plugins its game can see.</summary>
/// <param name="Unmanaged">The plugins no mod of the game provides, which stay as the file has them.</param>
public sealed record PluginsFile(
    string Path, bool StarFormat, IReadOnlySet<string> Installed, IReadOnlySet<string> Unmanaged);

/// <summary>
/// The plugin order of each profile, and which profile each plugins.txt belongs to: the one last
/// mounted. The file and the order of that profile are kept the same.
/// </summary>
public sealed class PluginOrders(
    LoadOrderService files, BethesdaDetector detector, GamePathResolver paths,
    IPluginProfileData profiles, IPluginSettings settings, IModManagerState state)
{
    private const string OrderKey = "order";
    private const string OwnersKey = "plugins-txt";

    public sealed class StoredOrder
    {
        public List<PluginState> Plugins { get; set; } = [];
    }

    public sealed class Owner
    {
        public string File { get; set; } = "";
        public long ProfileId { get; set; }
        public List<string> Listed { get; set; } = [];
    }

    public sealed class Owners
    {
        public List<Owner> All { get; set; } = [];
    }

    /// <summary>
    /// The game, or null when it is not a supported one, and its plugins.txt, or null when the prefix
    /// was not found.
    /// </summary>
    public (BethesdaGame? Game, PluginsFile? File) Find(
        string? executablePath, string? gameFolder, IReadOnlyList<IModInfo> mods)
    {
        var game = detector.Detect(executablePath, gameFolder);
        if (game == null) return (null, null);

        var path = paths.GetPluginsTextPath(game, executablePath, gameFolder, state.SteamAppId, state.WinePrefixPath);
        if (path == null) return (game, null);

        var data = GamePathResolver.GetDataFolder(gameFolder, executablePath);
        var installed = files.Installed(data, mods, game);
        return (game, new PluginsFile(path, game.UsesStarFormat, installed, files.Unmanaged(data, state.AllMods)));
    }

    /// <summary>Takes back into the profile what its plugins.txt has, when it is the owner.</summary>
    public void BringUpToDate(PluginsFile file, long profileId) => Current(file, profileId);

    /// <summary>The installed plugins of the profile, in its order.</summary>
    public List<PluginState> Show(PluginsFile file, long profileId) =>
        Installed(file, Current(file, profileId));

    /// <summary>
    /// Changes the installed plugins of the profile. False when plugins.txt is the profile's and could
    /// not be written, and then nothing changed.
    /// </summary>
    public bool Change(PluginsFile file, long profileId, Func<List<PluginState>, List<PluginState>> change)
    {
        var order = Current(file, profileId);
        order = PluginOrder.Arrange(order, change(Installed(file, order)));

        if (OwnerOf(file)?.ProfileId == profileId) return Write(file, profileId, order);

        Store(profileId, order);
        return true;
    }

    /// <summary>
    /// Gives plugins.txt to the profile being mounted, after taking back what its owner had there.
    /// False when it could not be written, and then the owner stays.
    /// </summary>
    public bool Mount(PluginsFile file, long profileId)
    {
        TakeOver(file, profileId);
        if (OwnerOf(file) is { } owner) ReadBack(file, owner);

        return Write(file, profileId, PluginOrder.Merge(Stored(profileId), file.Installed));
    }

    private List<PluginState> Current(PluginsFile file, long profileId)
    {
        TakeOver(file, profileId);
        if (OwnerOf(file) is { } owner && owner.ProfileId == profileId) ReadBack(file, owner);

        return PluginOrder.Merge(Stored(profileId), file.Installed);
    }

    private static List<PluginState> Installed(PluginsFile file, List<PluginState> order) =>
        order.Where(p => file.Installed.Contains(p.Name)).ToList();

    /// <summary>
    /// The first time a plugins.txt is seen: every profile of the game with no order gets the one in
    /// it, and the open profile becomes its owner.
    /// </summary>
    private void TakeOver(PluginsFile file, long openProfileId)
    {
        if (OwnerOf(file) != null || state.Profiles.All(p => p.Id != openProfileId)) return;
        if (ReadManaged(file) is not { } found) return;

        foreach (var profile in state.Profiles.Where(p => Stored(p.Id).Count == 0))
            Store(profile.Id, found);

        Own(file, openProfileId, found.Select(p => p.Name));
    }

    private void ReadBack(PluginsFile file, Owner owner)
    {
        if (ReadManaged(file) is not { } found) return;

        var stored = Stored(owner.ProfileId);
        var read = PluginOrder.ReadBack(stored, found, file.StarFormat, owner.Listed);
        if (!read.SequenceEqual(stored)) Store(owner.ProfileId, read);
    }

    private List<PluginState>? ReadManaged(PluginsFile file) =>
        files.Read(file.Path, file.StarFormat)?.Where(p => !file.Unmanaged.Contains(p.Name)).ToList();

    private bool Write(PluginsFile file, long profileId, List<PluginState> order)
    {
        var listed = Installed(file, order);
        if (files.Read(file.Path, file.StarFormat) is not { } current) return false;
        if (!files.Write(file.Path, PluginOrder.Keep(listed, current, file.Unmanaged), file.StarFormat)) return false;

        Store(profileId, order);
        Own(file, profileId, listed.Select(p => p.Name));
        return true;
    }

    private List<PluginState> Stored(long profileId) => profiles.Get<StoredOrder>(profileId, OrderKey).Plugins;

    private void Store(long profileId, List<PluginState> order) =>
        profiles.Set(profileId, OrderKey, new StoredOrder { Plugins = order });

    private Owner? OwnerOf(PluginsFile file) =>
        settings.Get<Owners>(OwnersKey).All.FirstOrDefault(o => Same(o.File, file.Path));

    private void Own(PluginsFile file, long profileId, IEnumerable<string> listed)
    {
        var owners = settings.Get<Owners>(OwnersKey);
        owners.All.RemoveAll(o => Same(o.File, file.Path));
        owners.All.Add(new Owner { File = file.Path, ProfileId = profileId, Listed = listed.ToList() });
        settings.Set(OwnersKey, owners);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
