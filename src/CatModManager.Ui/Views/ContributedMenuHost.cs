using System;
using System.Collections.Generic;
using Avalonia.Controls;
using CatModManager.Capabilities;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// Fills a menu with contributed entries, reporting through the window's status line and log. The
/// window's own menu and the mod list's context menu both contribute into it.
/// </summary>
internal static class ContributedMenuHost
{
    public static Action Fill(MainWindowViewModel vm, ItemsControl menu, IEnumerable<MenuEntry> entries) =>
        ContributedMenu.Fill(menu, entries,
            message     => vm.StatusMessage = message,
            (label, ex) => vm.LogError($"Menu action '{label}' failed", ex));
}
