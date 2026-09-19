using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Core.Services.GameDiscovery;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// A file written through its deployed link is the mod's own file, and CMM never undertook to keep
/// a mod's files as they were downloaded — what it gives back is the game folder.
///
/// So this is told, not fixed, and the whole worth of telling it is the name: one mod to reinstall
/// instead of a library to wonder about.
/// </summary>
[Integration]
public class EditedInPlaceNamesTheModTests : IDisposable
{
    private readonly IVfsOrchestrationService _orchestrator = Substitute.For<IVfsOrchestrationService>();
    private readonly MockLogService           _log          = new();
    private readonly List<string>             _logged       = [];
    private readonly ModListViewModel         _mods         = new();
    private readonly string                   _dir;

    public EditedInPlaceNamesTheModTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_Edited_" + Guid.NewGuid().ToString("N"));
        _log.OnLog += e => _logged.Add(e.Text);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    /// <summary>
    /// A mod whose folder really holds the file, because that is how the owner is found.
    ///
    /// Added in load order, highest first: the list renumbers <see cref="Mod.Priority"/> from the
    /// position on every insert, so a priority handed to the constructor would not survive.
    /// </summary>
    private Mod ModHolding(string name, params string[] relPaths)
    {
        string root = Path.Combine(_dir, name);

        foreach (var relPath in relPaths)
        {
            string full = Path.Combine(root, relPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "shipped");
        }

        var mod = new Mod(name, root, 0) { IsEnabled = true };
        _mods.AllMods.Add(mod);
        return mod;
    }

    private VfsLifecycleCoordinator Coordinator() =>
        new(_orchestrator, _log,
            () => new GameConfigViewModel(Substitute.For<IGameSupportService>(),
                                          Substitute.For<IGameDiscoveryService>(),
                                          Substitute.For<ILogService>()),
            () => _mods,
            () => { },
            Substitute.For<IFileDecisionMemory>(),
            () => 7, () => "/profiles/Default/overwrite", () => "Default");

    [Fact]
    public async Task TheModCarryingTheEditIsNamed()
    {
        ModHolding("SkyUI", "interface/skyui.swf");
        ModHolding("GraceJacket", "reframework/data/grace.json");

        _orchestrator.EditedInPlace.Returns(["reframework/data/grace.json"]);

        await Coordinator().ReviewWhatAppearedAsync();

        Assert.Contains(_logged, l => l.Contains("grace.json") && l.Contains("'GraceJacket'"));
        Assert.DoesNotContain(_logged, l => l.Contains("SkyUI"));
    }

    /// <summary>
    /// Two mods bringing the same path is the ordinary case, and only one of them was deployed. The
    /// mount picked by priority, so naming the other one would send the user to reinstall a mod
    /// whose file was never touched.
    /// </summary>
    [Fact]
    public async Task TheOneNamedIsTheOneThatWonThePath()
    {
        ModHolding("ENB Tweaks", "enbseries.ini");
        ModHolding("ENB Base", "enbseries.ini");

        _orchestrator.EditedInPlace.Returns(["enbseries.ini"]);

        await Coordinator().ReviewWhatAppearedAsync();

        Assert.Contains(_logged, l => l.Contains("'ENB Tweaks'"));
        Assert.DoesNotContain(_logged, l => l.Contains("'ENB Base'"));
    }

    /// <summary>
    /// A mod uninstalled between playing and unmounting leaves the path with no owner. Saying so
    /// beats saying nothing: the file is still the evidence, and a name invented to fill the
    /// sentence would send somebody to reinstall the wrong mod.
    /// </summary>
    [Fact]
    public async Task APathNobodyOwnsAnyMoreIsStillReported()
    {
        _orchestrator.EditedInPlace.Returns(["reframework/data/gone.json"]);

        await Coordinator().ReviewWhatAppearedAsync();

        Assert.Contains(_logged, l => l.Contains("gone.json") && l.Contains("the mod that provided it"));
    }

    /// <summary>Nothing edited says nothing. A line every session is a line nobody reads.</summary>
    [Fact]
    public async Task ASessionThatEditedNothingIsSilent()
    {
        ModHolding("SkyUI", "interface/skyui.swf");
        _orchestrator.EditedInPlace.Returns([]);

        await Coordinator().ReviewWhatAppearedAsync();

        Assert.DoesNotContain(_logged, l => l.Contains("written to while it was deployed"));
    }
}
