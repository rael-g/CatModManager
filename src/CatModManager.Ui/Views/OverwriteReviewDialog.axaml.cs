using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Ui.ViewModels;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Ui.Views;

/// <param name="Appeared">What the session left in the game folder and nobody has ruled on.</param>
/// <param name="RewrittenGameFiles">
/// How many files of the game something outside CMM rewrote during the session. Drives the warning,
/// which is shown only on evidence.
/// </param>
public record OverwriteReviewRequest(
    IReadOnlyList<AppearedFile> Appeared,
    string                      MountPoint,
    long                        GameId,
    IFileDecisionMemory         Memory,
    int                         RewrittenGameFiles = 0);

/// <summary>
/// Asks what is to become of what turned up in the game folder while the game was running.
///
/// It only opens when something has no answer yet. In a settled setup nothing does, and the whole
/// feature is a folder that stops getting dirty on its own.
/// </summary>
public partial class OverwriteReviewDialog : Window
{
    private readonly OverwriteReviewViewModel? _model;
    private readonly OverwriteReviewRequest?   _request;

    public OverwriteReviewDialog() : this(null) { }

    public OverwriteReviewDialog(OverwriteReviewRequest? request)
    {
        InitializeComponent();

        _request = request;

        if (request != null)
        {
            _model = new OverwriteReviewViewModel(request.Appeared, request.MountPoint,
                                                  request.RewrittenGameFiles);

            this.FindControl<TextBlock>("SummaryText")!.Text =
                $"{_model.FileCount} file(s) appeared in '{request.MountPoint}' during this session " +
                $"({MountScan.Bytes(_model.TotalSize)}). Nothing has been moved or deleted.";

            if (_model.WarnAboutRewrites)
            {
                this.FindControl<Border>("RewriteWarning")!.IsVisible = true;
                this.FindControl<TextBlock>("RewriteWarningText")!.Text =
                    $"{_model.RewrittenGameFiles} file(s) of the game were rewritten by something " +
                    $"outside CMM during this session. That usually means the platform updated it — " +
                    $"if so, Ignore is the safe answer.";
            }

            var root = this.FindControl<TreeView>("FileTree")!;
            root.ItemsSource = _model.Root.Children;
        }

        this.FindControl<Button>("CaptureAllBtn")!.Click += (_, _) => _model?.ApplyToAll(FileDisposition.Capture);
        this.FindControl<Button>("IgnoreAllBtn")!.Click  += (_, _) => _model?.ApplyToAll(FileDisposition.Ignore);
        this.FindControl<Button>("DiscardAllBtn")!.Click += (_, _) => _model?.ApplyToAll(FileDisposition.Discard);

        this.FindControl<Button>("ManageBtn")!.Click += async (_, _) => await ManageAsync();
        this.FindControl<Button>("OkBtn")!.Click     += async (_, _) => { await RecordAsync(); Close(); };
    }

    /// <summary>
    /// Shows the review and records what was answered. The dispositions are not carried out here —
    /// the caller does that, with the memory it just wrote.
    /// </summary>
    public static async Task ShowAsync(Window owner, OverwriteReviewRequest request)
    {
        if (request.Appeared.Count == 0) return;
        await new OverwriteReviewDialog(request).ShowDialog(owner);
    }

    private async Task ManageAsync()
    {
        if (_request == null) return;
        await DecisionManagerDialog.ShowAsync(this, _request.GameId, _request.Memory);
    }

    /// <summary>Writes down what was answered. A row left blank says nothing and records nothing.</summary>
    internal async Task RecordAsync()
    {
        if (_model == null || _request == null) return;

        foreach (var decision in _model.Decisions())
            await _request.Memory.RememberAsync(_request.GameId, decision.RelPath, decision.Disposition);
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
