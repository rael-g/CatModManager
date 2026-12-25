using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Ui.ViewModels;

/// <summary>One line of the window of a recipe. A line that opens holds the lines under it.</summary>
public sealed partial class RecipeRow : ObservableObject
{
    private const double Indent = 20;
    private const double Spacing = 3;

    /// <summary>Tells the line apart between two times the list is made.</summary>
    public required string Key { get; init; }
    public required string Title { get; init; }
    public string Explanation { get; init; } = "";
    public int Depth { get; init; }
    public bool IsHeader { get; init; }
    public bool CanCheck { get; init; }
    public IReadOnlyList<RecipeRow> Children { get; init; } = [];

    /// <summary>What the button of the line says, or "" when it has none.</summary>
    public string ActionText { get; init; } = "";
    public ICommand? Action { get; init; }

    public bool CanOpen => Children.Count > 0;
    public bool HasAction => Action != null;
    public Thickness Margin => new(Depth * Indent, Spacing, 0, Spacing);
    public string Chevron => CanOpen ? IsOpen ? "▾" : "▸" : "";

    [ObservableProperty] private string _detail = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Chevron))] private bool _isOpen;
    [ObservableProperty] private bool _isChecked;
}

/// <summary>The sections and lines a window about a recipe lists.</summary>
public abstract partial class RecipeRowsViewModel : ObservableObject
{
    public ObservableCollection<RecipeRow> Rows { get; } = new();

    [RelayCommand]
    private void Toggle(RecipeRow row)
    {
        int at = Rows.IndexOf(row);
        if (at < 0 || !row.CanOpen) return;

        row.IsOpen = !row.IsOpen;
        if (row.IsOpen) Insert(at + 1, row.Children);
        else
            while (at + 1 < Rows.Count && Rows[at + 1].Depth > row.Depth) Rows.RemoveAt(at + 1);
    }

    /// <summary>Lists these, keeping open and ticked what the user had so.</summary>
    protected void ShowRows(IReadOnlyList<RecipeRow> rows)
    {
        var before = Rows.ToDictionary(r => r.Key);
        foreach (var row in rows.SelectMany(AndUnder))
            if (before.TryGetValue(row.Key, out var was))
            {
                row.IsOpen = was.IsOpen;
                row.IsChecked = was.IsChecked;
            }

        Rows.Clear();
        Insert(0, rows);
    }

    protected static IEnumerable<RecipeRow> AndUnder(RecipeRow row) =>
        row.Children.SelectMany(AndUnder).Prepend(row);

    private int Insert(int at, IReadOnlyList<RecipeRow> rows)
    {
        foreach (var row in rows)
        {
            Rows.Insert(at++, row);
            if (row.IsOpen) at = Insert(at, row.Children);
        }
        return at;
    }

    protected static RecipeRow? Section(
        string key, string title, string explanation, bool open, IEnumerable<RecipeRow> lines)
    {
        var children = lines.ToList();
        return children.Count == 0 ? null : new RecipeRow
        {
            Key = key, Title = title, Detail = children.Count(c => c.Depth == 1).ToString(),
            Explanation = explanation, IsHeader = true, Children = children, IsOpen = open,
        };
    }

    protected static RecipeRow Line(
        string key, string title, string detail = "", int depth = 1, string explanation = "") =>
        new() { Key = key, Title = title, Detail = detail, Depth = depth, Explanation = explanation };

    protected static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";
}
