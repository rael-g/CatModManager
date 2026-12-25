using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Imports;
using CatModManager.Core.Recipes;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>What the window of an import needs from whoever shows it.</summary>
/// <param name="AskFolder">Asks for a folder, under a title. Null when the user gave up.</param>
/// <param name="OpenPage">Opens an address the user clicked.</param>
/// <param name="Imported">Takes in the profile that was made.</param>
/// <param name="Close">Leaves the window.</param>
/// <param name="Failed">Logs what went wrong after there was nothing left to take back.</param>
/// <param name="FindPlugin">Opens the search on the plugin with exactly that id.</param>
public sealed record ImportScreen(
    Func<string, Task<string?>> AskFolder, Action<string> OpenPage, Func<long, Task> Imported,
    Action<ImportOutcome> Close, Action<string, Exception> Failed, Func<string, Task>? FindPlugin = null);

/// <summary>Says what importing a recipe would do, and does it once confirmed.</summary>
public sealed partial class ImportRecipeViewModel : RecipeRowsViewModel, IDisposable
{
    private readonly Func<CancellationToken, Task<OpenedRecipe?>> _open;
    private readonly ImportScreen _screen;
    private readonly string _path;
    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<int, string> _folders = new();
    private readonly Dictionary<int, RecipeRow> _optional = new();
    private OpenedRecipe? _opened;
    private bool _disposed;
    private ImportPlan? _plan;

    /// <param name="fromDownload">The file may also be installed as any mod.</param>
    public ImportRecipeViewModel(
        Func<CancellationToken, Task<OpenedRecipe?>> open, string path, bool fromDownload, ImportScreen screen)
    {
        (_open, _path, _screen, CanInstallAsMod) = (open, path, screen, fromDownload);
        ProfileName = Path.GetFileNameWithoutExtension(path);
    }

    public bool CanInstallAsMod { get; }

    [ObservableProperty] private string _heading = "Import recipe";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _instructions = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasPrograms;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Missing))] [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private string _profileName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Missing))] [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private bool _trustPrograms;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Missing))] [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private bool _isBusy;

    /// <summary>The recipe is being imported, which nothing interrupts.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand), nameof(InstallAsModCommand))]
    private bool _isImporting;

    private bool CanLeave => !IsImporting;

    private bool CanImport => !IsBusy && _plan != null && !Lacks().Any();

    /// <summary>Everything Import waits for, or "" when it does not wait for the user.</summary>
    public string Missing =>
        !IsBusy && _plan != null && Lacks().ToList() is { Count: > 0 } lacks
            ? $"Before importing: {string.Join(", ", lacks)}."
            : "";

    private IEnumerable<string> Lacks()
    {
        var unplaced = _plan!.MountPoints.Select((p, i) => (p, i))
            .Where(x => x.p.Action == MountPointAction.ChooseFolder && !_folders.ContainsKey(x.i))
            .Select(x => x.p.MountPoint.Name)
            .ToList();
        if (unplaced.Count > 0)
            yield return "choose a folder for " + (unplaced.Count == 1
                ? unplaced[0]
                : $"{string.Join(", ", unplaced.SkipLast(1))} and {unplaced[^1]}");
        if (HasPrograms && !TrustPrograms) yield return "confirm the programs";
        if (string.IsNullOrWhiteSpace(ProfileName)) yield return "name the profile";
    }

    public async Task LoadAsync()
    {
        IsBusy = IsLoading = true;
        Status = "Reading the file…";
        try
        {
            _opened = await _open(_closing.Token);
            if (_opened == null)
            {
                _screen.Close(ImportOutcome.NotARecipe);
                return;
            }
            if (_disposed)
            {
                _opened.Dispose();
                return;
            }

            // With every optional mod ticked, so that each says what ticking it would do.
            _plan = _opened.Plan(Enumerable.Range(0, _opened.Recipe.Mods.Count).ToHashSet());
            Show(_opened, _plan);
            Status = "";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Status = ex.Message; }
        finally
        {
            IsBusy = IsLoading = false;
            OnPropertyChanged(nameof(Missing));
            ImportCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task Import()
    {
        IsBusy = IsImporting = true;
        Status = "Importing…";
        long profile;
        try
        {
            var chosen = _optional.Where(o => o.Value.IsChecked).Select(o => o.Key).ToHashSet();
            profile = await _opened!.ImportAsync(ProfileName, chosen, _folders);
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            IsBusy = IsImporting = false;
            if (_disposed) _opened!.Dispose();
            return;
        }

        // The profile is made: the window stays busy until it is gone, so that it cannot be made twice.
        try { await _screen.Imported(profile); }
        catch (Exception ex) { _screen.Failed($"Could not show the imported profile '{ProfileName}'", ex); }

        IsImporting = false;
        if (_disposed) _opened.Dispose();
        _screen.Close(ImportOutcome.Imported);
    }

    [RelayCommand(CanExecute = nameof(CanLeave))]
    private void InstallAsMod() => _screen.Close(ImportOutcome.AsMod);

    [RelayCommand(CanExecute = nameof(CanLeave))]
    private void Cancel() => _screen.Close(ImportOutcome.Closed);

    public void Dispose()
    {
        _disposed = true;
        _closing.Cancel();
        // An import copies from what was opened, and lets go of it when it ends.
        if (!IsImporting) _opened?.Dispose();
    }

    private void Show(OpenedRecipe opened, ImportPlan plan)
    {
        var recipe = opened.Recipe;
        Heading = $"Import \"{Path.GetFileName(_path)}\"";
        Instructions = recipe.Instructions ?? "";
        HasPrograms = opened.RunnableOverrides().Any();

        var packed = opened.Files.Sum(f => new FileInfo(f.Path).Length);
        Summary = Count(plan.Mods.Count(m => !m.Mod.Optional), "mod") +
                  (plan.Mods.Count(m => m.Mod.Optional) is > 0 and var optional ? $" and {optional} optional" : "") +
                  " for a new profile. No other profile changes." +
                  (packed > 0 ? $" The file unpacks {FileSize.Text(packed)}." : "");

        ShowRows(Sections(opened, plan).ToList());
    }

    private enum Way { LookFor, Download, Here, Has }

    private static Way WayOf(PlannedMod mod) =>
        mod.Action == ModAction.Enable ? Way.Has
        : mod.Packages.Any(p => p.Source == PackageSource.PointAtFile) ? Way.LookFor
        : mod.Packages.Any(p => p.Source == PackageSource.Download) ? Way.Download
        : Way.Here;

    private IEnumerable<RecipeRow> Sections(OpenedRecipe opened, ImportPlan plan)
    {
        var mods = plan.Mods.Select((mod, position) => (mod, position)).ToList();

        RecipeRow? Of(Way way, string title, string explanation, bool open) =>
            Section(way.ToString(), title, explanation, open, mods
                .Where(m => !m.mod.Mod.Optional && WayOf(m.mod) == way)
                .Select(m => ModLine($"{way}/{m.position}", m.mod)));

        var points = plan.MountPoints.Select((point, position) => (point, position)).ToList();
        var outside = points.Where(p => p.point.Action == MountPointAction.ChooseFolder
                                        || p.point is { Action: MountPointAction.Use, MountPoint.Path: null });

        return new[]
        {
            Section("folders", "Folders outside the game",
                "A folder other than the one shown makes another mount point.", open: true,
                outside.Select(p => FolderLine(p.position, p.point))),
            Section("programs", "Programs among the overrides", "They can do anything your user can.", open: true,
                opened.RunnableOverrides().Select(f => Line("program/" + f.Entry, InMountPoint(opened, f.Entry)))),
            Of(Way.LookFor, "To look for", "DOWNLOADS will ask for each file.", open: true),
            Section("optional", "Optional", "Tick what you want.", open: true,
                mods.Where(m => m.mod.Mod.Optional).Select(m => Optional(m.position, m.mod))),
            Section("not-applied", "Not done by CatModManager", "The recipe asks for it.", open: true,
                opened.Recipe.NotApplied.Select((asked, i) =>
                    Line($"not-applied/{i}", asked.What, explanation: string.Join(", ", asked.Mods)))),
            Section("plugins", "Missing plugins", "Their data is kept, and is there when they appear.", open: true,
                plan.MissingPlugins.Select(MissingPlugin)),
            Section("create", "Mount points to create", "", open: true,
                points.Where(p => p.point.Action == MountPointAction.Create).Select(p => Line(
                    $"create/{p.position}", p.point.MountPoint.Name,
                    p.point.MountPoint.Path is { Length: > 0 } path ? path : "game folder"))),
            Overrides(opened, plan),
            Of(Way.Download, "To download", "", open: true),
            Of(Way.Here, "Already on this computer", "Installed from the downloads folder or the recipe.", open: false),
            Of(Way.Has, "The game has them", "They are enabled.", open: false),
        }.OfType<RecipeRow>();
    }

    private RecipeRow MissingPlugin(string plugin) => _screen.FindPlugin is not { } find
        ? Line("plugin/" + plugin, plugin)
        : new RecipeRow
        {
            Key = "plugin/" + plugin,
            Title = plugin,
            Depth = 1,
            ActionText = "Find",
            Action = new AsyncRelayCommand(() => find(plugin)),
        };

    private RecipeRow FolderLine(int position, PlannedMountPoint point)
    {
        RecipeRow? row = null;
        row = new RecipeRow
        {
            Key = $"folder/{position}",
            Title = point.MountPoint.Name,
            Depth = 1,
            ActionText = point.Action == MountPointAction.ChooseFolder ? "Choose…" : "Change…",
            Action = new AsyncRelayCommand(async () =>
            {
                if (await _screen.AskFolder($"Folder of {point.MountPoint.Name}") is not { } folder) return;

                _folders[position] = folder;
                row!.Detail = folder;
                OnPropertyChanged(nameof(Missing));
                ImportCommand.NotifyCanExecuteChanged();
            }),
        };
        row.Detail = point.Folder ?? "not chosen";
        return row;
    }

    private RecipeRow Optional(int position, PlannedMod mod)
    {
        var way = WayOf(mod) switch
        {
            Way.Has => "the game has it",
            Way.Download => "to download",
            Way.LookFor => "to look for",
            _ => "on this computer",
        };
        var line = ModLine($"optional/{position}", mod, way, canCheck: true);
        _optional[position] = line;
        return line;
    }

    private RecipeRow ModLine(string key, PlannedMod mod, string? way = null, bool canCheck = false)
    {
        var renamed = mod.Action == ModAction.Install && mod.Name != mod.Mod.Name ? $"as \"{mod.Name}\"" : null;
        var asks = mod.Packages.Any(p => p.Entry is { Result: null, Contents: null }) ? "installer may ask" : null;
        var page = mod.Packages.Select(p => p.Entry.Page).FirstOrDefault(p => p != null);

        var explanation = string.Join("\n", new[]
        {
            mod.SameBy switch
            {
                SameModBy.Package => "Taken as the same by its package alone: one side has no recorded result.",
                SameModBy.Origin => "Taken as the same by where it came from: one side has no hash.",
                SameModBy.NameAndVersion => "Taken as the same by name and version: neither has a package.",
                _ => null,
            },
            mod.NoResultBecause,
            mod.Mod.Instructions,
            page?.Text,
        }.Where(t => !string.IsNullOrWhiteSpace(t)));

        return new RecipeRow
        {
            Key = key,
            Title = mod.Mod.Name,
            Detail = string.Join(" · ",
                new[] { mod.Mod.Version, renamed, asks, way }.Where(t => !string.IsNullOrEmpty(t))),
            Explanation = explanation,
            Depth = 1,
            CanCheck = canCheck,
            ActionText = page?.Url == null ? "" : "Open page",
            Action = page?.Url is { } url ? new RelayCommand(() => _screen.OpenPage(url)) : null,
        };
    }

    private static string InMountPoint(OpenedRecipe opened, string entry)
    {
        var parts = entry.Replace('\\', '/').Split('/', 3);
        return parts.Length == 3 && int.TryParse(parts[1], out var at) && at >= 0
               && at < opened.Recipe.MountPoints.Count
            ? $"{opened.Recipe.MountPoints[at].Name}: {parts[2]}"
            : entry;
    }

    private static RecipeRow? Overrides(OpenedRecipe opened, ImportPlan plan)
    {
        var folders = plan.MountPoints.Select((point, position) =>
        {
            var files = opened.Overrides
                .Where(f => f.Entry.Replace('\\', '/').StartsWith(
                    $"{RecipeArchive.OverridesFolder}{position}/", StringComparison.Ordinal))
                .ToList();
            return files.Count == 0 ? null : new RecipeRow
            {
                Key = $"override/{position}",
                Title = point.MountPoint.Name,
                Detail = $"{Count(files.Count, "file")} · {FileSize.Text(files.Sum(f => new FileInfo(f.Path).Length))}",
                Depth = 1,
                Children = files.Select(f => Line(
                    "override/" + f.Entry, f.Entry.Replace('\\', '/').Split('/', 3)[2], depth: 2)).ToList(),
            };
        }).OfType<RecipeRow>();

        return Section("overrides", "Overrides", "They go to the capture folders of the new profile.", open: true,
            folders);
    }
}
