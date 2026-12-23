using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
    public static Action Fill(MainWindowViewModel vm, ItemsControl menu, IEnumerable<MenuEntry> entries, string source = "") =>
        ContributedMenu.Fill(menu, entries, Status(vm), LogError(vm), source);

    public static void FillButtons(MainWindowViewModel vm, Panel panel, IEnumerable<MenuEntry> entries) =>
        ContributedButtons.Fill(panel, entries, Status(vm), LogError(vm));

    public static Task InvokeAsync(MainWindowViewModel vm, MenuEntry entry) =>
        entry.InvokeAsync(Status(vm), LogError(vm));

    private static Action<string> Status(MainWindowViewModel vm) => message => vm.StatusMessage = message;

    private static Action<string, Exception> LogError(MainWindowViewModel vm) =>
        (label, ex) => vm.LogError($"Menu action '{label}' failed", ex);
}
