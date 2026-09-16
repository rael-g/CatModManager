using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CatModManager.Ui.ViewModels;

public partial class GameDetectionDialogViewModel : ObservableObject
{
    private readonly IGameDiscoveryService _discovery;
    private readonly IConfigService _configService;

    [ObservableProperty] private bool              _isScanning = true;
    [ObservableProperty] private string            _status     = "Scanning Steam, GOG and Epic…";
    [ObservableProperty] private GameInstallation? _selectedInstallation;
    [ObservableProperty] private IGameSupport?     _selectedGameMode;
    [ObservableProperty] private string?           _selectedSearchFolder;

    public ObservableCollection<GameInstallation> Installations      { get; } = new();
    public ObservableCollection<IGameSupport>     AvailableSupports  { get; } = new();

    /// <summary>Folders the user added, shown so they can be taken back out.</summary>
    public ObservableCollection<string>           SearchFolders      { get; } = new();

    public GameInstallation? Result      { get; private set; }
    public IGameSupport?     ResultMode  { get; private set; }

    public GameDetectionDialogViewModel(
        IGameDiscoveryService discovery,
        IEnumerable<IGameSupport> availableSupports,
        IConfigService configService)
    {
        _discovery = discovery;
        _configService = configService;
        foreach (var s in availableSupports)
            AvailableSupports.Add(s);
        foreach (var f in configService.Current.GameSearchFolders)
            SearchFolders.Add(f);
    }

    /// <summary>
    /// Adds a folder to search and rescans. Saved immediately: the user stated where their games
    /// are, and that answer outlives the dialog whether or not they pick a game from it.
    /// </summary>
    public async Task AddSearchFolderAsync(string folder, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(folder)) return;
        if (SearchFolders.Contains(folder)) return;

        SearchFolders.Add(folder);
        _configService.Current.GameSearchFolders.Add(folder);
        _configService.Save();

        await ScanAsync(ct);
    }

    public async Task RemoveSearchFolderAsync(string folder, CancellationToken ct = default)
    {
        if (!SearchFolders.Remove(folder)) return;

        _configService.Current.GameSearchFolders.Remove(folder);
        _configService.Save();

        await ScanAsync(ct);
    }

    public async Task ScanAsync(CancellationToken ct = default)
    {
        IsScanning = true;
        Status     = SearchFolders.Count > 0
            ? "Scanning Steam, GOG, Epic and your folders…"
            : "Scanning Steam, GOG and Epic…";
        Installations.Clear();

        var found = await _discovery.ScanAsync(ct);
        foreach (var inst in found)
            Installations.Add(inst);

        IsScanning = false;
        Status = found.Count == 0
            ? "No games found. Add the folder your games are in."
            : $"{found.Count} game(s) found.";

        if (Installations.Count > 0)
            SelectedInstallation = Installations[0];
    }

    partial void OnSelectedInstallationChanged(GameInstallation? value)
    {
        // Pre-select the detected game mode, or generic if none.
        SelectedGameMode = value?.DetectedSupport
            ?? AvailableSupports[0];
    }

    public void Apply()
    {
        Result     = SelectedInstallation;
        ResultMode = SelectedGameMode;
    }
}
