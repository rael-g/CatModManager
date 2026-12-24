using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Tests.Support;
using CatModManager.Ui.Plugins;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

[Integration]
public sealed class RemoveModNamesProfilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-removenames-" + Path.GetRandomFileName());
    private CycleRig _rig = null!;
    private readonly AppSessionState _session = new();
    private MainWindowViewModel _app = null!;

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    private async Task<long> NewProfileAsync(string name, params string[] enabled)
    {
        await _app.ProfileManager.NewProfileCommand.ExecuteAsync(null);
        foreach (var mod in _app.Library.AllMods.Where(m => enabled.Contains(m.Name))) mod.IsEnabled = true;
        await _app.ProfileManager.FinishSavesAsync();
        long id = _app.ProfileManager.CurrentProfile!.Id;
        await _rig.Profiles.RenameProfileAsync(id, name);
        return id;
    }

    [AvaloniaFact]
    public async Task TheConfirmationNamesTheOtherProfilesWhereAnyOfTheModsIsEnabled()
    {
        _rig = new CycleRig(_root);
        await _rig.CreateGameAsync();
        _app = await App.StartAsync(_rig, _session);
        foreach (var name in new[] { "armour", "water", "unused" })
        {
            CycleRig.Write(Path.Combine(_root, "sources", name, name + ".dds"), name);
            await _app.Installer.InstallModAtMountPointAsync(Path.Combine(_root, "sources", name), null);
        }
        await _app.ProfileManager.FinishSavesAsync();
        await NewProfileAsync("Survival", "armour");
        await NewProfileAsync("Test", "water");
        await NewProfileAsync("Idle");
        var asked = new List<IReadOnlyList<string>>();
        _app.ConfirmModRemoval = (_, profiles) => { asked.Add(profiles); return Task.FromResult(false); };
        foreach (var mod in _app.Library.AllMods) mod.IsEnabled = true;

        await RemoveAsync("armour", "water");
        await RemoveAsync("unused");

        Assert.Equal(["Default", "Survival", "Test"], asked[0].Order());
        Assert.Equal(["Default"], asked[1]);
    }

    private Task RemoveAsync(params string[] names) =>
        _session.RemoveModsAction!([.. _app.Library.AllMods.Where(m => names.Contains(m.Name))]);
}
