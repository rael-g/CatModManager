using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

[Integration]
public class FilesTabViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CMM_FilesVm_" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private Mod AMod(string name)
    {
        var folder = Path.Combine(_dir, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.ini"), "x");
        return new Mod(name, folder, 0);
    }

    [Fact]
    public void AConflictReportThatFailsIsLoggedAndTheFilesStay()
    {
        var state   = Substitute.For<IModManagerState>();
        var log     = Substitute.For<IPluginLogger>();
        var failure = new InvalidOperationException("boom");
        state.GetConflictsAsync(default!).ReturnsForAnyArgs(
            Task.FromException<IReadOnlyList<ModConflict>>(failure));
        state.InspectedMod.Returns(AMod("only"));

        var tab = new FilesTabViewModel(state, () => Task.CompletedTask, log);

        Assert.Single(tab.Files);
        log.Received().LogError("Failed to read the conflict report", failure);
    }

    [Fact]
    public void TheMarksOfAModNoLongerShownAreIgnored()
    {
        var state = Substitute.For<IModManagerState>();
        var first = AMod("first");
        var slow  = new TaskCompletionSource<IReadOnlyList<ModConflict>>();
        state.GetConflictsAsync(default!).ReturnsForAnyArgs(
            slow.Task, Task.FromResult<IReadOnlyList<ModConflict>>([]));
        state.InspectedMod.Returns(first);
        var tab = new FilesTabViewModel(state, () => Task.CompletedTask, Substitute.For<IPluginLogger>());

        state.InspectedMod.Returns(AMod("second"));
        state.InspectedModChanged += Raise.Event<Action>();
        slow.SetResult([new ModConflict("a.ini", "Other", Wins: false)]);

        var root = Assert.Single(tab.Files);
        Assert.Equal("second", root.Name);
        Assert.False(((ModFileNode)root.Children.Single()).IsLost);
    }
}
