using System.Collections.Generic;
using CatModManager.Capabilities;
using CatModManager.Core.Models;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// The mod list seen as something draggable. The priority order, and what saving it means, stay in
/// <see cref="ModListViewModel"/> — this only answers the four questions a drag asks.
/// </summary>
internal sealed class ModListReorderSource : IReorderSource<Mod>
{
    private readonly ModListViewModel _list;

    private ModListReorderSource(ModListViewModel list) => _list = list;

    /// <summary>Null when the window has no view model yet, which is the case while it is built.</summary>
    public static ModListReorderSource? For(object? dataContext) =>
        dataContext is MainWindowViewModel vm ? new ModListReorderSource(vm.ModList) : null;

    public bool CanReorder => _list.IsReorderEnabled;

    public IReadOnlyList<Mod> Items => _list.DisplayedMods;

    public void Begin(Mod held) => _list.BeginDragReorder(held);

    public void MovePast(Mod held, Mod displaced) => _list.DragOver(displaced);

    public void End() => _list.EndDragReorder();
}
