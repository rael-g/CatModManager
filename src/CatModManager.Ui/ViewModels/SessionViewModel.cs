using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using CatModManager.PluginSdk;
using CatModManager.Theme;
using CatModManager.Ui.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>
/// Which game and profile are open and whether they are mounted, as the sidebar shows them. It
/// knows only what a plugin could: everything here comes from <see cref="IModManagerState"/>.
/// </summary>
public partial class SessionViewModel : ObservableObject
{
    private readonly IModManagerState _state;

    public SessionViewModel(IModManagerState state)
    {
        _state = state;
        _state.SessionChanged += Refresh;
        Refresh();
    }

    [ObservableProperty] private IReadOnlyList<ManagedGame> _games    = [];
    [ObservableProperty] private IReadOnlyList<GameProfile> _profiles = [];

    /// <summary>The open game. Setting another opens it.</summary>
    public ManagedGame? CurrentGame
    {
        get => Games.FirstOrDefault(g => g.IsOpen);
        set { if (value is { IsOpen: false }) Switch(_state.SwitchGameAsync(value.Id)); }
    }

    /// <summary>The open profile. Setting another opens it, unless the user chooses to stay.</summary>
    public GameProfile? CurrentProfile
    {
        get => Profiles.FirstOrDefault(p => p.IsOpen);
        set { if (value is { IsOpen: false }) Switch(_state.SwitchProfileAsync(value.Id)); }
    }

    public string MountText  => _state.IsMounted ? "Unmount" : "Mount";
    public string MountIcon  => _state.IsMounted ? "◉" : "○";
    public IBrush MountColor => _state.IsMounted ? CmmPalette.Brushes.StatusActive : CmmPalette.Brushes.TextSubtle;

    [RelayCommand] private Task ToggleMount() => _state.IsMounted ? _state.UnmountAsync() : _state.MountAsync();

    /// <summary>Usable while a launch is under way: launching again starts the search for the game over.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)] private Task Launch() => _state.LaunchGameAsync();

    [RelayCommand] private Task AddModFromArchive() => WorkspaceActions.AddModFromArchiveAsync(_state);
    [RelayCommand] private Task AddModFromFolder()  => WorkspaceActions.AddModFromFolderAsync(_state);

    private void Refresh()
    {
        Games    = _state.Games;
        Profiles = _state.Profiles;
        ShowWhatIsOpen();
        OnPropertyChanged(nameof(MountText));
        OnPropertyChanged(nameof(MountIcon));
        OnPropertyChanged(nameof(MountColor));
    }

    /// <summary>A selector keeps what was picked in it, so a refused switch has to put it back.</summary>
    private void Switch(Task<bool> switching) => CmmHandler.Run(async () =>
    {
        try { await switching; }
        finally { ShowWhatIsOpen(); }
    });

    private void ShowWhatIsOpen()
    {
        OnPropertyChanged(nameof(CurrentGame));
        OnPropertyChanged(nameof(CurrentProfile));
    }
}
