using System;
using Avalonia.LogicalTree;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

public class ExportRecipeViewModelTests
{
    private readonly IRecipeExport _export = Substitute.For<IRecipeExport>();
    private readonly IExportDraft _draft = Substitute.For<IExportDraft>();
    private string? _path = "recipe";
    private string? _suggested;

    public ExportRecipeViewModelTests()
    {
        _export.ExamineAsync(default).ReturnsForAnyArgs(Task.FromResult(_draft));
        _draft.Report.Returns(Report(unrecognised: 2));
    }

    [Fact]
    public void ItSaysItIsLookingUntilTheProfileWasLookedAt()
    {
        var looking = new TaskCompletionSource<IExportDraft>();
        _export.ExamineAsync(default).ReturnsForAnyArgs(looking.Task);
        var model = Model();

        _ = model.LoadAsync();

        Assert.True(model.IsLoading);
        Assert.False(model.SaveCommand.CanExecute(null));
        Assert.Empty(model.Rows);
    }

    [Fact]
    public async Task WhatNeedsAttentionIsOpenAndTheCompleteOnesAreACountThatOpens()
    {
        var model = await LoadedAsync();

        Assert.Equal(
            ["NoResult", "NoResult/1", "overrides", "one", "Complete"], model.Rows.Select(r => r.Key));
        var complete = model.Rows[^1];
        Assert.Equal("1", complete.Detail);

        model.ToggleCommand.Execute(complete);
        Assert.Equal("Complete/0", model.Rows[^1].Key);

        model.ToggleCommand.Execute(complete);
        Assert.Equal("Complete", model.Rows[^1].Key);
    }

    [Fact]
    public async Task SavingTakesTheTickedFoldersAndSuggestsTheProfileName()
    {
        var model = await LoadedAsync();

        await model.SaveCommand.ExecuteAsync(null);
        model.Rows.Single(r => r.Key == "one").IsChecked = true;
        await model.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Survival.cmmrecipe", _suggested);
        var saved = _draft.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IExportDraft.SaveAsync))
            .Select(c => (IReadOnlyCollection<string>)c.GetArguments()[1]!).ToList();
        Assert.Empty(saved[0]);
        Assert.Equal(["one"], saved[1]);
        Assert.Equal("Saved to recipe", model.Status);
    }

    [Fact]
    public async Task GivingUpTheSaveDialogWritesNothing()
    {
        var model = await LoadedAsync();
        _path = null;

        await model.SaveCommand.ExecuteAsync(null);

        await _draft.DidNotReceiveWithAnyArgs().SaveAsync(default!, default!, default);
    }

    [Fact]
    public async Task AFailedSaveIsSaidAndCanBeTriedAgain()
    {
        _draft.SaveAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromException(new Exception("disk full")));
        var model = await LoadedAsync();

        await model.SaveCommand.ExecuteAsync(null);

        Assert.Equal("disk full", model.Status);
        Assert.True(model.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task StoppingCancelsTheSave()
    {
        var writing = new TaskCompletionSource();
        _draft.SaveAsync(default!, default!, default).ReturnsForAnyArgs(call =>
        {
            call.ArgAt<CancellationToken>(2).Register(() => writing.TrySetCanceled());
            return writing.Task;
        });
        var model = await LoadedAsync();

        var saving = model.SaveCommand.ExecuteAsync(null);
        Assert.True(model.IsBusy);
        model.Stop();
        await saving;

        Assert.Equal("Cancelled.", model.Status);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task RecogniseSaysWhatItFoundAndKeepsWhatWasTicked()
    {
        _draft.RecogniseAsync(default, default).ReturnsForAnyArgs(_ =>
        {
            _draft.Report.Returns(Report(unrecognised: 0));
            return Task.FromResult(new Recognition(2, 1, ["Source: offline"]));
        });
        var model = await LoadedAsync();
        Assert.Equal("Recognise files (2 packages)", model.RecogniseText);
        model.Rows.Single(r => r.Key == "one").IsChecked = true;

        await model.RecogniseCommand.ExecuteAsync(null);

        Assert.Equal("Recognised 1 of 2 packages asked about.\nSource: offline", model.Status);
        Assert.True(model.Rows.Single(r => r.Key == "one").IsChecked);
        Assert.False(model.RecogniseCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task ALongListBuildsOnlyTheLinesThatShow()
    {
        _draft.Report.Returns(new ExportReport("Big", Enumerable.Range(0, 300)
            .Select(i => new ExportedMod($"Mod {i}", "1", ExportState.Neither, null)).ToList(), [], [], [], [], 0));
        var window = new ExportRecipeWindow(_export);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var model = (ExportRecipeViewModel)window.DataContext!;
        var lines = Assert.Single(window.GetLogicalDescendants().OfType<ListBox>());

        Assert.True(model.Rows.Count > 300);
        Assert.InRange(lines.GetVisualDescendants().OfType<ListBoxItem>().Count(), 1, 80);
        window.Close();
    }

    private ExportRecipeViewModel Model() => new(_export, suggested =>
    {
        _suggested = suggested;
        return Task.FromResult(_path);
    });

    private async Task<ExportRecipeViewModel> LoadedAsync()
    {
        var model = Model();
        await model.LoadAsync();
        return model;
    }

    private static ExportReport Report(int unrecognised) => new("Survival",
        [
            new ExportedMod("Fine", "1", ExportState.Complete, new FileChanges([], [], [])),
            new ExportedMod("Asks", "1", ExportState.NoResult, new FileChanges([], [], [])),
        ],
        [], [], [new ExportFolder("one", "Folder", "Data", 1, 1, [])], [], unrecognised);
}
