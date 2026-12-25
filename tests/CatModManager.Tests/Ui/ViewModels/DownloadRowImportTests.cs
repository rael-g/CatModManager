using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

public class DownloadRowImportTests
{
    private static DownloadRow Row(DownloadState state, string source, bool forImport = true, string? message = null)
    {
        var row = new DownloadRow(1);
        row.Update(new DownloadItem(1, 1, source, "ref")
        {
            Name = "Armour", State = state, ForImport = forImport,
            Message = message,
        }, "", actionable: true);
        return row;
    }

    [Fact]
    public void AFileNoSourceGetsIsChosenByTheUserOrGivenUp()
    {
        var row = Row(DownloadState.WaitingForUser, "", message: "Look on the author's page.");

        Assert.Equal(("Waiting for your file", "Look on the author's page."), (row.StateText, row.Note));
        Assert.True(row.CanChooseFile && row.CanRemove);
        Assert.False(row.CanCancel || row.CanRetry || row.CanOpenPage || row.ShowsPageHint);
    }

    [Fact]
    public void AFileThatArrivedAndNeedsTheUserSaysSo()
    {
        var row = Row(DownloadState.Completed, "test", message: "The installer has a question.");

        Assert.Equal(("Answer…", "The installer has a question."), (row.InstallText, row.Note));
        Assert.True(row.CanInstall);
        Assert.False(row.CanChooseFile);
    }

    [Fact]
    public void ADownloadOfNoImportIsAsItWas()
    {
        var row = Row(DownloadState.Completed, "test", forImport: false);

        Assert.Equal(("Downloaded", "Install"), (row.StateText, row.InstallText));
        Assert.False(row.CanChooseFile);
    }
}
