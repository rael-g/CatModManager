using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using CatModManager.Core.Services;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// The rules CMM applies on its own, where they can be read, changed and dropped.
///
/// Discard is the one answer with no way back, and it is carried out without asking again. A memory
/// that cannot be inspected would make that a silent deletion the user has no way to reach.
/// </summary>
public partial class DecisionManagerDialog : Window
{
    private readonly ObservableCollection<DecisionRow> _rows = [];

    private readonly IFileDecisionMemory? _memory;
    private readonly long                 _gameId;

    public DecisionManagerDialog() : this(0, null) { }

    public DecisionManagerDialog(long gameId, IFileDecisionMemory? memory)
    {
        InitializeComponent();

        _gameId = gameId;
        _memory = memory;

        this.FindControl<ItemsControl>("Rows")!.ItemsSource = _rows;
        this.FindControl<Button>("CloseBtn")!.Click += (_, _) => Close();
    }

    public static async Task ShowAsync(Window owner, long gameId, IFileDecisionMemory memory)
    {
        var dialog = new DecisionManagerDialog(gameId, memory);
        await dialog.LoadAsync();
        await dialog.ShowDialog(owner);
    }

    internal async Task LoadAsync()
    {
        if (_memory == null) return;

        _rows.Clear();
        foreach (var decision in (await _memory.LoadAsync(_gameId)).All())
            _rows.Add(new DecisionRow(decision, Rewrite));

        this.FindControl<TextBlock>("EmptyText")!.IsVisible = _rows.Count == 0;
    }

    /// <summary>
    /// The write started by the last change to a row. A combo box cannot await, so the write is
    /// started and left running; this is the handle on it.
    /// </summary>
    internal Task LastWrite { get; private set; } = Task.CompletedTask;

    private void Rewrite(DecisionRow row)
    {
        if (_memory != null) LastWrite = _memory.RememberAsync(_gameId, row.RelPath, row.Disposition);
    }

    private void OnForget(object? sender, RoutedEventArgs e)
    {
        if (_memory == null || (sender as Button)?.DataContext is not DecisionRow row) return;

        LastWrite = _memory.ForgetAsync(_gameId, row.RelPath);
        _rows.Remove(row);

        this.FindControl<TextBlock>("EmptyText")!.IsVisible = _rows.Count == 0;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
