using CommunityToolkit.Mvvm.ComponentModel;
using CatModManager.Core.Models;

namespace CatModManager.Ui.ViewModels;

public partial class ModInspectorViewModel : ViewModelBase
{
    [ObservableProperty] private int _selectedTab = 0;

    /// <summary>
    /// What the inspector is showing. Its own, not the mod list's: a capture folder is never in that
    /// list, and a screen that cannot reach the inspector is a screen whose rows cannot be read.
    /// </summary>
    [ObservableProperty] private Mod? _mod;
}
