using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace CatModManager.Theme;

/// <summary>The window a dialog belongs to, for code that was not handed one.</summary>
public static class CmmWindow
{
    /// <summary>The application's main window, or null while there is none.</summary>
    public static Window? Main =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
}
