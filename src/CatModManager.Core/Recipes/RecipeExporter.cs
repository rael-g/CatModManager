using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <param name="Folder">The mod folder, or the capture folder.</param>
public sealed record ProfileMod(
    string Name, string Version, IReadOnlyList<string> Groups, bool Pinned, bool Enabled,
    string? MountPointId, string Folder, bool IsCapture = false, bool AwaitsFirstInstall = false);

/// <summary>The open profile as it stood when its export was asked for.</summary>
public sealed record ProfileSnapshot
{
    public required ManagedGame Game { get; init; }
    public long ProfileId { get; init; }
    public string ProfileName { get; init; } = "";
    public string? Definition { get; init; }
    public string ExecutablePath { get; init; } = "";
    public string GameFolder { get; init; } = "";

    /// <summary>The default first.</summary>
    public IReadOnlyList<MountPointDef> MountPoints { get; init; } = [];

    public IReadOnlyList<ProfileMod> Mods { get; init; } = [];

    /// <summary>Folders of this machine that must not be named.</summary>
    public IReadOnlyList<string> PrivateFolders { get; init; } = [];
}

/// <summary>Turns the open profile into a recipe file.</summary>
public sealed class RecipeExporter(
    IInstallDataStore installData,
    IPluginDataStore pluginData,
    Func<IReadOnlyList<IDownloadSource>> sources,
    ILogService log)
{
    /// <summary>The downloads a profile still waits for, by its id.</summary>
    public Func<long, IReadOnlyList<string>> Waiting { get; init; } = _ => [];

    public async Task<IExportDraft> ExamineAsync(ProfileSnapshot profile, CancellationToken cancellation)
    {
        // Plugins are asked for their data on the thread that asked for the export.
        var data = pluginData.ForRecipe(profile.ProfileId,
            profile.Mods.Where(m => m.Enabled).Select(m => new EnabledMod(m.Name, m.Folder)).ToList());
        var waiting = Waiting(profile.ProfileId);

        return await Task.Run<IExportDraft>(async () =>
        {
            var mods = new List<Examined>();
            foreach (var mod in profile.Mods.Where(m => m.Enabled && !m.IsCapture && !m.AwaitsFirstInstall))
            {
                cancellation.ThrowIfCancellationRequested();
                var packages = await installData.LoadAsync(profile.Game.Id, mod.Folder);
                mods.Add(new Examined(mod, packages, Changes(mod, packages, cancellation)));
            }

            return new Draft(this, profile, data, waiting, mods, Overrides(profile, cancellation));
        }, cancellation);
    }

    private FileChanges? Changes(ProfileMod mod, IReadOnlyList<InstallData> packages, CancellationToken cancellation)
    {
        try { return ChangedByHand.Of(mod.Folder, packages, cancellation); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogError($"Could not look for changes in '{mod.Name}'", ex);
            return null;
        }
    }

    private List<Captured> Overrides(ProfileSnapshot profile, CancellationToken cancellation)
    {
        var folders = new List<Captured>();
        foreach (var mod in profile.Mods.Where(m => m.Enabled && m.IsCapture))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!Directory.Exists(mod.Folder)) continue;

            var files = Directory.EnumerateFiles(mod.Folder, "*", InstalledFiles.EveryFileButLinks)
                .Order(StringComparer.Ordinal)
                .Select(path => (
                    Override: new ExportOverride(mod.MountPointId, Path.GetRelativePath(mod.Folder, path), path),
                    new FileInfo(path).Length))
                .ToList();
            if (files.Count > 0)
                folders.Add(new Captured(mod, files.Select(f => f.Override).ToList(), files.Sum(f => f.Length)));
        }
        return folders;
    }

    private sealed record Examined(ProfileMod Mod, IReadOnlyList<InstallData> Packages, FileChanges? Changes);

    private sealed record Captured(ProfileMod Mod, IReadOnlyList<ExportOverride> Files, long Bytes);

    private sealed class Draft : IExportDraft
    {
        private readonly RecipeExporter _exporter;
        private readonly ProfileSnapshot _profile;
        private readonly RecipePluginData _pluginData;
        private readonly IReadOnlyList<string> _waiting;
        private readonly List<Examined> _mods;
        private readonly List<Captured> _captured;

        public Draft(
            RecipeExporter exporter, ProfileSnapshot profile,
            RecipePluginData pluginData,
            IReadOnlyList<string> waiting, List<Examined> mods, List<Captured> captured)
        {
            _exporter = exporter;
            _profile = profile;
            _pluginData = pluginData;
            _waiting = waiting;
            _mods = mods;
            _captured = captured;
            Report = Describe();
        }

        public ExportReport Report { get; private set; }

        public async Task<Recognition> RecogniseAsync(
            IProgress<(int Done, int Total)>? progress, CancellationToken cancellation)
        {
            var unknown = Unrecognised().ToList();
            var sources = _exporter.Sources();
            var unreachable = new Dictionary<IDownloadSource, string>();
            int done = 0, found = 0;

            try
            {
                foreach (var package in unknown)
                {
                    cancellation.ThrowIfCancellationRequested();
                    progress?.Report((done, unknown.Count));
                    if (await OriginOf(package.Key, package.First(), sources, unreachable, cancellation) is { } origin)
                    {
                        await Keep(package.Key, origin);
                        found++;
                    }
                    done++;
                    if (sources.Count > 0 && sources.Count == unreachable.Count) break;
                }
                progress?.Report((done, unknown.Count));
            }
            finally { Report = Describe(); }

            return new Recognition(done, found, unreachable.Values.ToList());
        }

        public Task SaveAsync(string path, IReadOnlyCollection<string> overrides, CancellationToken cancellation) =>
            Task.Run(() =>
            {
                var chosen = _captured.Where(c => overrides.Contains(c.Mod.Folder)).SelectMany(c => c.Files);
                var built = Build(chosen.ToList());
                RecipeArchive.Write(path, built.Recipe, built.Attachments, cancellation);
                _exporter.Log.Log($"Exported the profile '{_profile.ProfileName}' as a recipe.");
            }, cancellation);

        /// <summary>The names of the packages without origin, by their hash.</summary>
        private IEnumerable<IGrouping<string, string>> Unrecognised() =>
            _mods.SelectMany(m => m.Packages)
                .Where(p => p.Origin == null && p.Package?.Md5 != null)
                .GroupBy(p => p.Package!.Md5!, p => p.Package!.FileName, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The only file the sources give for the hash, or among several the one named like the package.
        /// </summary>
        private async Task<ModOrigin?> OriginOf(
            string md5, string fileName, IReadOnlyList<IDownloadSource> sources,
            Dictionary<IDownloadSource, string> unreachable, CancellationToken cancellation)
        {
            var answers = new List<(string Source, RecognisedFile File)>();
            foreach (var source in sources.Where(s => !unreachable.ContainsKey(s)))
            {
                try
                {
                    var files = await source.RecogniseAsync(md5, _profile.Game, cancellation);
                    answers.AddRange(files.Select(f => (source.Id, f)));
                }
                catch (Exception ex) when (!cancellation.IsCancellationRequested)
                {
                    _exporter.Log.LogError($"'{source.DisplayName}' could not be asked about a package", ex);
                    unreachable[source] = $"{source.DisplayName}: {ex.Message}";
                }
            }

            var chosen = answers.Count == 1
                ? answers
                : answers.Where(a => string.Equals(a.File.FileName, fileName, StringComparison.OrdinalIgnoreCase))
                    .ToList();
            return chosen.Count > 0 ? new ModOrigin(chosen[0].Source, chosen[0].File.Reference) : null;
        }

        private async Task Keep(string md5, ModOrigin origin)
        {
            for (int i = 0; i < _mods.Count; i++)
            {
                var mod = _mods[i];
                bool Wants(InstallData p) =>
                    p.Origin == null && string.Equals(p.Package?.Md5, md5, StringComparison.OrdinalIgnoreCase);
                if (!mod.Packages.Any(Wants)) continue;

                await _exporter.Store.SetOriginAsync(_profile.Game.Id, mod.Mod.Folder, md5, origin);
                _mods[i] = mod with
                {
                    Packages = mod.Packages.Select(p => Wants(p) ? p with { Origin = origin } : p).ToList(),
                };
            }
        }

        private BuiltRecipe Build(IReadOnlyList<ExportOverride> overrides)
        {
            var examined = _mods.ToDictionary(m => m.Mod, m => m.Packages, ReferenceEqualityComparer.Instance);
            return RecipeBuilder.Build(new ExportProfile
            {
                Definition = _profile.Definition,
                ExecutablePath = _profile.ExecutablePath,
                GameFolder = _profile.GameFolder,
                PrivateFolders = _profile.PrivateFolders,
                MountPoints = _profile.MountPoints,
                Mods = _profile.Mods
                    .Where(m => examined.ContainsKey(m))
                    .Select(m => new ExportMod(m.Name, m.Version, m.Groups, m.Pinned, m.Enabled, m.MountPointId,
                                               RecipeInstallData.ToEntries(examined[m])))
                    .ToList(),
                Overrides = overrides,
                PluginData = _pluginData.Values,
                PluginDataFailed = _pluginData.Failed,
                PluginsNotLoaded = _pluginData.NotLoaded,
            });
        }

        private ExportReport Describe()
        {
            var built = Build([]);
            var mods = _mods.Zip(built.Recipe.Mods,
                (mod, written) => new ExportedMod(
                    mod.Mod.Name, mod.Mod.Version, ExportStates.Of(written), mod.Changes)).ToList();

            var folders = _captured.Select(captured =>
            {
                var mountPoint = _profile.MountPoints.FirstOrDefault(mp => string.Equals(
                        mp.Id, captured.Mod.MountPointId, StringComparison.OrdinalIgnoreCase))
                    ?? _profile.MountPoints.FirstOrDefault();
                var withheld = Build(captured.Files).Withheld.Except(built.Withheld).ToList();
                return new ExportFolder(captured.Mod.Folder, captured.Mod.Name, mountPoint?.Name ?? "",
                                        captured.Files.Count, captured.Bytes, withheld);
            }).ToList();

            return new ExportReport(
                _profile.ProfileName,
                mods,
                _profile.Mods.Where(m => m.Enabled && !m.IsCapture && m.AwaitsFirstInstall)
                    .Select(m => m.Name).ToList(),
                _waiting,
                folders,
                built.Withheld,
                Unrecognised().Count());
        }
    }

    private IInstallDataStore Store => installData;
    private ILogService Log => log;
    private IReadOnlyList<IDownloadSource> Sources() => sources();
}
