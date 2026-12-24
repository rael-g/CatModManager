using System.Collections.Generic;
using CatModManager.Capabilities;
using CmmPlugin.BethesdaTools.Models;

namespace CmmPlugin.BethesdaTools.Tabs;

/// <summary>
/// The load order seen as something draggable. The list is always in load order — there is no sort
/// or filter to make a drop position meaningless — so it is reorderable whenever it is editable.
/// </summary>
internal sealed class LoadOrderReorderSource : IReorderSource<EspEntry>
{
    private readonly PluginsTabViewModel _vm;

    public LoadOrderReorderSource(PluginsTabViewModel vm) => _vm = vm;

    public bool CanReorder => _vm.CanEdit;

    public IReadOnlyList<EspEntry> Items => _vm.Entries;

    public void Begin(EspEntry held) { }

    public void MovePast(EspEntry held, EspEntry displaced) => _vm.MovePast(held, displaced);

    public void End() => _vm.SaveMoves();
}
