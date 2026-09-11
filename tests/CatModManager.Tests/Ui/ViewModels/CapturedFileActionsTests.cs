using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The Files tab is where the capture folder is emptied. What it hands the host is a path inside the
/// mod, built from the folder on screen — the one thing between a right-click and a file moving.
/// </summary>
[Integration]
public class CapturedFileActionsTests : IDisposable
{
    private readonly string                _dir;
    private readonly Mod                   _overwrite;
    private readonly ModInspectorViewModel _inspector;

    public CapturedFileActionsTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_FilesTab_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "SKSE", "Plugins"));
        File.WriteAllText(Path.Combine(_dir, "SKSE", "Plugins", "enb.ini"), "x");
        File.WriteAllText(Path.Combine(_dir, "d3d11.log"), "x");

        _overwrite = new Mod("captures", _dir, 0) { IsOverwrite = true };
        _inspector = new ModInspectorViewModel(new MockLogService());
        _inspector.OnModChanged(_overwrite);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public async Task ActingOnAnEntryAtTheRootPassesItsName()
    {
        string? asked = null;
        _inspector.Promote = (_, rel) => { asked = rel; return Task.CompletedTask; };

        await _inspector.PromoteToModCommand.ExecuteAsync(new ModFileItem("d3d11.log", false, 1));

        Assert.Equal("d3d11.log", asked);
    }

    [Fact]
    public async Task ActingInsideAFolderPassesTheWholePathBelowTheMod()
    {
        _inspector.NavigateIntoCommand.Execute(new ModFileItem("SKSE", true, 0));
        _inspector.NavigateIntoCommand.Execute(new ModFileItem("Plugins", true, 0));

        string? asked = null;
        _inspector.ReturnToOrigin = (_, rel) => { asked = rel; return Task.CompletedTask; };

        await _inspector.SendBackToGameFolderCommand.ExecuteAsync(new ModFileItem("enb.ini", false, 1));

        Assert.Equal(Path.Combine("SKSE", "Plugins", "enb.ini"), asked);
    }

    /// <summary>The way back up is a row like any other, and it names no file.</summary>
    [Fact]
    public async Task TheRowThatGoesUpIsNotSomethingToActOn()
    {
        _inspector.NavigateIntoCommand.Execute(new ModFileItem("SKSE", true, 0));

        bool asked = false;
        _inspector.Promote = (_, _) => { asked = true; return Task.CompletedTask; };

        await _inspector.PromoteToModCommand.ExecuteAsync(new ModFileItem("..", true, 0));

        Assert.False(asked);
    }

    /// <summary>
    /// Taking the last file out of a folder takes the folder with it, and the tab was standing in it.
    /// </summary>
    [Fact]
    public void RefreshingClimbsOutOfAFolderThatIsNoLongerThere()
    {
        _inspector.NavigateIntoCommand.Execute(new ModFileItem("SKSE", true, 0));
        _inspector.NavigateIntoCommand.Execute(new ModFileItem("Plugins", true, 0));

        Directory.Delete(Path.Combine(_dir, "SKSE"), true);
        _inspector.Refresh();

        Assert.Equal("", _inspector.CurrentFolderPath);
        Assert.Contains(_inspector.Files, f => f.Name == "d3d11.log");
    }
}
