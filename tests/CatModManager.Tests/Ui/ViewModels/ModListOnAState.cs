using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using NSubstitute;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>The mod list screen over a real library, joined by the session contract and nothing else.</summary>
internal sealed class ModListOnAState : ModListViewModel
{
    public ModLibrary Library { get; }

    public ModListOnAState() : this(new ModLibrary()) { }

    private ModListOnAState(ModLibrary library) : base(StateOver(library)) => Library = library;

    private static IModManagerState StateOver(ModLibrary library)
    {
        var state = Substitute.For<IModManagerState>();
        IModInfo? inspected = null;

        state.AllMods.Returns(_ => library.AllMods.ToList());
        state.InspectedMod.Returns(_ => inspected);
        state.When(s => s.InspectedMod = Arg.Any<IModInfo?>()).Do(call =>
        {
            inspected = call.Arg<IModInfo?>();
            state.InspectedModChanged += Raise.Event<Action>();
        });
        state.When(s => s.MoveMod(Arg.Any<IModInfo>(), Arg.Any<IModInfo>()))
             .Do(call => library.MoveMod((Mod)call.ArgAt<IModInfo>(0), (Mod)call.ArgAt<IModInfo>(1)));
        state.When(s => s.ChangeTogether(Arg.Any<Action>()))
             .Do(call => library.Batch(() => { call.Arg<Action>()(); return true; }));
        state.HoldSaves().Returns(_ => library.HoldSaves());
        library.Changed += () => state.ModsChanged += Raise.Event<Action>();
        return state;
    }

    public ObservableCollection<Mod> AllMods => Library.AllMods;
    public Action?            AutoSave         { set => Library.AutoSave = value; }
    public Func<IDisposable>? SuppressAutoSave { set => Library.SuppressAutoSave = value; }

    public int  PinnedCount                              => Library.PinnedCount;
    public void UpdatePriorities()                       => Library.UpdatePriorities();
    public void UpdateGroups()                           => Library.NotifyChanged();
    public void EnforcePinnedBand()                      => Library.EnforcePinnedBand();
    public void InsertNewMod(Mod mod)                    => Library.InsertNewMod(mod);
    public void SetPinned(Mod mod, bool pinned)          => Library.SetPinned(mod, pinned);
    public void ApplyLoadOrder(IEnumerable<Mod> ordered) => Library.ApplyLoadOrder(ordered);
    public void MoveMod(int from, int to)                => Library.MoveMod(AllMods[from], AllMods[to]);
    public IDisposable SuppressUpdates()                 => Library.SuppressUpdates();
    public T Batch<T>(Func<T> change)                    => Library.Batch(change);
}
