using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>One line of the export window. A line that opens holds the lines under it.</summary>
public sealed partial class ExportRow : ObservableObject
{
    private const double Indent = 20;
    private const double Spacing = 3;

    /// <summary>Tells the line apart between two looks at the profile.</summary>
    public required string Key { get; init; }
    public required string Title { get; init; }
    public string Detail { get; init; } = "";
    public string Explanation { get; init; } = "";
    public int Depth { get; init; }
    public bool IsHeader { get; init; }
    public bool CanCheck { get; init; }
    public IReadOnlyList<ExportRow> Children { get; init; } = [];

    public bool CanOpen => Children.Count > 0;
    public Thickness Margin => new(Depth * Indent, Spacing, 0, Spacing);
    public string Chevron => CanOpen ? IsOpen ? "▾" : "▸" : "";

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Chevron))] private bool _isOpen;
    [ObservableProperty] private bool _isChecked;
}

/// <summary>Says what exporting the open profile would write, and writes it.</summary>
public sealed partial class ExportRecipeViewModel : ObservableObject
{
    private const int FilesShownOpen = 20;

    private readonly IRecipeExport _export;
    private readonly Func<string, Task<string?>> _askPath;
    private CancellationTokenSource? _work;
    private IExportDraft? _draft;

    /// <param name="askPath">Asks where to save, given a name to suggest. Null when the user gave up.</param>
    public ExportRecipeViewModel(IRecipeExport export, Func<string, Task<string?>> askPath)
    {
        _export = export;
        _askPath = askPath;
    }

    public ObservableCollection<ExportRow> Rows { get; } = new();

    [ObservableProperty] private string _heading = "Export recipe";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _recogniseText = "Recognise files";
    [ObservableProperty] private bool _isLoading;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecogniseCommand), nameof(SaveCommand))]
    private bool _isBusy;

    private bool CanRecognise => !IsBusy && _draft?.Report.Unrecognised > 0;
    private bool CanSave => !IsBusy && _draft != null;

    public Task LoadAsync() => Run(async cancellation =>
    {
        IsLoading = true;
        try
        {
            Status = "Looking at your mods…";
            _draft = await _export.ExamineAsync(cancellation);
            Show(_draft.Report);
            Status = "";
        }
        finally { IsLoading = false; }
    });

    [RelayCommand(CanExecute = nameof(CanRecognise))]
    private Task Recognise() => Run(async cancellation =>
    {
        var draft = _draft!;
        Status = "Asking the sources…";
        var progress = new Progress<(int Done, int Total)>(at =>
        {
            if (IsBusy) Status = $"Asking the sources… {at.Done} of {at.Total}";
        });
        try
        {
            var found = await draft.RecogniseAsync(progress, cancellation);
            Status = string.Join("\n", found.Unreachable.Prepend(
                $"Recognised {found.Found} of {Count(found.Asked, "package")} asked about."));
        }
        finally { Show(draft.Report); }
    });

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        var path = await _askPath(PortableFileName.Clean(_draft!.Report.ProfileName) + ".cmmrecipe");
        if (path == null) return;

        await Run(async cancellation =>
        {
            Status = "Saving…";
            var chosen = Rows.Where(r => r.CanCheck && r.IsChecked).Select(r => r.Key).ToList();
            await _draft.SaveAsync(path, chosen, cancellation);
            Status = $"Saved to {path}";
        });
    }

    /// <summary>Stops what is being done, if anything is.</summary>
    [RelayCommand]
    public void Stop() => _work?.Cancel();

    [RelayCommand]
    private void Toggle(ExportRow row)
    {
        int at = Rows.IndexOf(row);
        if (at < 0 || !row.CanOpen) return;

        row.IsOpen = !row.IsOpen;
        if (row.IsOpen) Insert(at + 1, row.Children);
        else
            while (at + 1 < Rows.Count && Rows[at + 1].Depth > row.Depth) Rows.RemoveAt(at + 1);
    }

    private async Task Run(Func<CancellationToken, Task> work)
    {
        using var cancellation = new CancellationTokenSource();
        _work = cancellation;
        IsBusy = true;
        try { await work(cancellation.Token); }
        catch (OperationCanceledException) { Status = "Cancelled."; }
        catch (Exception ex) { Status = ex.Message; }
        finally
        {
            _work = null;
            IsBusy = false;
        }
    }

    private int Insert(int at, IReadOnlyList<ExportRow> rows)
    {
        foreach (var row in rows)
        {
            Rows.Insert(at++, row);
            if (row.IsOpen) at = Insert(at, row.Children);
        }
        return at;
    }

    private void Show(ExportReport report)
    {
        var before = Rows.ToDictionary(r => r.Key);
        Heading = $"Export \"{report.ProfileName}\"";
        Summary = Describe(report);
        RecogniseText = report.Unrecognised > 0
            ? $"Recognise files ({Count(report.Unrecognised, "package")})"
            : "Recognise files";

        var rows = Sections(report).ToList();
        foreach (var row in rows.SelectMany(AndUnder))
            if (before.TryGetValue(row.Key, out var was))
            {
                row.IsOpen = was.IsOpen;
                row.IsChecked = was.IsChecked;
            }

        Rows.Clear();
        Insert(0, rows);
        RecogniseCommand.NotifyCanExecuteChanged();
    }

    private static IEnumerable<ExportRow> AndUnder(ExportRow row) =>
        row.Children.SelectMany(AndUnder).Prepend(row);

    private static string Describe(ExportReport report)
    {
        var total = report.Mods.Count;
        var complete = report.Mods.Count(m => m.State == ExportState.Complete);
        return total == 0 ? "No enabled mod to export."
            : complete < total ? $"{Count(total, "enabled mod")}, {total - complete} of them will need the user on the other side."
            : total == 1 ? "The enabled mod downloads and installs by itself."
            : $"All {total} enabled mods download and install by themselves.";
    }

    /// <summary>What needs attention first.</summary>
    private static IEnumerable<ExportRow> Sections(ExportReport report)
    {
        ExportRow? State(ExportState state, string title, string explanation, bool open) =>
            Section(state.ToString(), title, explanation, open, report.Mods
                .Select((mod, position) => (mod, position))
                .Where(m => m.mod.State == state)
                .Select(m => Line($"{state}/{m.position}", m.mod.Name, m.mod.Version)));

        var changed = report.Mods.Select((mod, position) => (mod, position))
            .Where(m => m.mod.Changes is { Any: true }).ToList();
        var fewFiles = changed.Sum(m => m.mod.Changes!.Added.Count + m.mod.Changes.Missing.Count
                                        + m.mod.Changes.Modified.Count) <= FilesShownOpen;

        return new[]
        {
            State(ExportState.Neither, "To be looked for",
                "Only the name and the version go in the recipe.", open: true),
            State(ExportState.NoResult, "Installer to be answered",
                "Downloads by itself, and the user answers the installer.", open: true),
            State(ExportState.NoOrigin, "File to be picked",
                "The user points at the file, the hash confirms it, and it installs by itself.", open: true),
            Section("changed", "Changed by hand", "A recipe repeats the install, not the edit.", open: true,
                changed.Select(m => Changed(m.position, m.mod, fewFiles))),
            Section("withheld", "Left out: they name a folder of this computer", "", open: true,
                report.Withheld.Select((what, i) => Line($"withheld/{i}", what))),
            Section("waiting", "Left out: still waited for", "Downloads this profile does not have yet.", open: true,
                report.Waiting.Select((name, i) => Line($"waiting/{i}", name))),
            Section("unfinished", "Left out: not installed", "No install of these has finished.", open: true,
                report.NotInstalled.Select((name, i) => Line($"unfinished/{i}", name))),
            Section("overrides", "Overrides",
                "Tick what goes with the recipe. What is ticked goes as it is.", open: true,
                report.Overrides.Select(Folder)),
            Section("unknown", "Cannot tell whether they were changed",
                "Nothing says what their installs left.", open: false,
                report.Mods.Select((mod, position) => (mod, position)).Where(m => m.mod.Changes == null)
                    .Select(m => Line($"unknown/{m.position}", m.mod.Name, m.mod.Version))),
            State(ExportState.Complete, "Complete", "Download and install by themselves.", open: false),
        }.OfType<ExportRow>();
    }

    private static ExportRow? Section(
        string key, string title, string explanation, bool open, IEnumerable<ExportRow> lines)
    {
        var children = lines.ToList();
        return children.Count == 0 ? null : new ExportRow
        {
            Key = key, Title = title, Detail = children.Count(c => c.Depth == 1).ToString(),
            Explanation = explanation, IsHeader = true, Children = children, IsOpen = open,
        };
    }

    private static ExportRow Line(string key, string title, string detail = "", int depth = 1) =>
        new() { Key = key, Title = title, Detail = detail, Depth = depth };

    private static ExportRow Changed(int position, ExportedMod mod, bool open)
    {
        var changes = mod.Changes!;
        var kinds = new[] { ("added", changes.Added), ("missing", changes.Missing), ("modified", changes.Modified) };
        return new ExportRow
        {
            Key = $"changed/{position}",
            Title = mod.Name,
            Detail = string.Join(", ", kinds.Where(k => k.Item2.Count > 0).Select(k => $"{k.Item2.Count} {k.Item1}")),
            Depth = 1,
            IsOpen = open,
            Children = kinds.SelectMany(k => k.Item2.Select(path =>
                Line($"changed/{position}/{k.Item1}/{path}", path, k.Item1, depth: 2))).ToList(),
        };
    }

    private static ExportRow Folder(ExportFolder folder) => new()
    {
        Key = folder.Id,
        Title = folder.Name,
        Detail = $"{folder.MountPoint} · {Count(folder.Files, "file")} · {FileSize.Text(folder.Bytes)}",
        Depth = 1,
        CanCheck = true,
        IsOpen = true,
        Children = folder.Withheld
            .Select((what, i) => Line($"{folder.Id}/withheld/{i}", "Left out: " + what, depth: 2)).ToList(),
    };

    private static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";
}
