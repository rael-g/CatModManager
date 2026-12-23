using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Capabilities;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// The Files tab is where the capture folder is emptied. What it hands the host is a path inside the
/// mod — the one thing between a right-click and a file moving.
/// </summary>
[Integration]
public class CapturedFileActionsTests : IDisposable
{
    private readonly string            _dir;
    private readonly Mod               _overwrite;
    private readonly IModManagerState  _state = Substitute.For<IModManagerState>();
    private readonly FilesTabViewModel _tab;

    public CapturedFileActionsTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "CMM_FilesTab_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "SKSE", "Plugins"));
        File.WriteAllText(Path.Combine(_dir, "SKSE", "Plugins", "enb.ini"), "x");
        File.WriteAllText(Path.Combine(_dir, "d3d11.log"), "x");

        _overwrite = new Mod("captures", _dir, 0) { IsOverwrite = true };
        _state.InspectedMod.Returns(_overwrite);
        _tab = new FilesTabViewModel(_state, () => Task.CompletedTask, Substitute.For<IPluginLogger>());
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private ModFileNode Root => _tab.Files.Single();

    private ModFileNode Node(string relPath) =>
        (ModFileNode)relPath.Split('/')
            .Aggregate((FileTreeNode)Root, (n, name) => n.Children.Single(c => c.Name == name));

    [Fact]
    public async Task ActingOnAnEntryAtTheRootPassesItsName()
    {
        string? asked = null;
        _state.PromoteCaptureAsync(default!, default!)
              .ReturnsForAnyArgs(call => { asked = call.ArgAt<string>(1); return Task.FromResult(true); });

        await _tab.PromoteToModCommand.ExecuteAsync(Node("d3d11.log"));

        Assert.Equal("d3d11.log", asked);
    }

    /// <summary>
    /// A row deep in the tree names itself in full. There is no folder "on screen" to build a path
    /// from any more — the node is the path.
    /// </summary>
    [Fact]
    public async Task ActingInsideAFolderPassesTheWholePathBelowTheMod()
    {
        string? asked = null;
        _state.ReturnCaptureAsync(default!, default!)
              .ReturnsForAnyArgs(call => { asked = call.ArgAt<string>(1); return Task.FromResult(true); });

        await _tab.SendBackToGameFolderCommand.ExecuteAsync(Node("SKSE/Plugins/enb.ini"));

        Assert.Equal(Path.Combine("SKSE", "Plugins", "enb.ini"), asked);
    }

    /// <summary>
    /// The root row stands for the mod folder itself. Moving it out of itself means nothing, so it
    /// names no file and the action does not fire.
    /// </summary>
    [Fact]
    public async Task TheModsOwnRowIsNotSomethingToActOn()
    {
        await _tab.PromoteToModCommand.ExecuteAsync(Root);

        await _state.DidNotReceiveWithAnyArgs().PromoteCaptureAsync(default!, default!);
    }

    /// <summary>Whatever the folder holds after a file leaves it is what the tab shows next.</summary>
    [Fact]
    public async Task RefreshingShowsTheFolderAsItIsNow()
    {
        _state.ReturnCaptureAsync(default!, default!).ReturnsForAnyArgs(Task.FromResult(true));
        var entry = Node("SKSE/Plugins/enb.ini");
        Directory.Delete(Path.Combine(_dir, "SKSE"), true);

        await _tab.SendBackToGameFolderCommand.ExecuteAsync(entry);

        Assert.Equal(["d3d11.log"], Root.Children.Select(c => c.Name));
    }

    /// <summary>
    /// The capture folder is worth seeing whole: a file three levels down is exactly the one nobody
    /// would have gone looking for.
    /// </summary>
    [Fact]
    public void TheWholeFolderIsOnScreenAtOnce()
    {
        Assert.Equal("SKSE/Plugins/enb.ini", Node("SKSE/Plugins/enb.ini").RelPath);
    }
}
