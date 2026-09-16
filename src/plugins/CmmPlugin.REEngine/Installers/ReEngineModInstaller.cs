using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CatModManager.PluginSdk;
using CmmPlugin.REEngine.Services;

namespace CmmPlugin.REEngine.Installers;

/// <summary>
/// Mod installer for RE Engine games.
/// </summary>
public class ReEngineModInstaller : IModInstaller
{
    private readonly IModManagerState _state;
    private readonly IArchiveExtractor _extractor;
    private readonly IPluginLogger _log;

    public ReEngineModInstaller(IModManagerState state, IArchiveExtractor extractor, IPluginLogger log)
    {
        _state = state;
        _extractor = extractor;
        _log = log;
    }

    /// <summary>
    /// Only an archive holding several variants of the same mod, because that is the only one this
    /// plugin can answer better than the install dialog.
    ///
    /// Claiming an archive takes the dialog away from the user, and with it the chance to say which
    /// folder is the mod root. Every other layout — packed in a folder, loose at the root, a readme
    /// sitting next to the mod — is that question, and guessing at it here is guessing where the app
    /// already knows how to ask.
    /// </summary>
    public bool CanInstall(string archivePath)
    {
        if (ReEngineDetector.Detect(_state.GameExecutablePath, _state.DataFolderPath) == null) return false;
        if (!IsArchive(archivePath)) return false;

        try
        {
            return ReEngineVariants.IsVariantArchive(_extractor.GetFileList(archivePath));
        }
        catch (Exception ex)
        {
            _log.LogError($"[RE Engine] Could not read the archive '{archivePath}'", ex);
            return false;
        }
    }

    public async Task<InstallResult> InstallAsync(string archivePath, IInstallContext ctx)
    {
        List<string> variantFolders;
        try
        {
            variantFolders = ReEngineVariants.FoldersIn(_extractor.GetFileList(archivePath));
        }
        catch (Exception ex)
        {
            _log.LogError($"[RE Engine] Could not read the archive '{archivePath}'", ex);
            return InstallResult.Failure($"[RE Engine] Failed to read archive: {ex.Message}");
        }

        // Nothing to choose between: install the archive as it is rather than opening a picker with
        // one entry. CanInstall declines these, so reaching here means something called in directly.
        if (variantFolders.Count < 2)
            return InstallResult.Success(new Dictionary<string, string> { [""] = "" });

        var chosenVariants = await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var mainWindow = (Application.Current?.ApplicationLifetime
                as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            return await ReEngineVariantPicker.AskAsync(mainWindow!, variantFolders);
        });

        if (chosenVariants.Count == 0)
            return InstallResult.Failure("Installation cancelled.");

        var mapping = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var variant in chosenVariants)
            mapping[variant + "/"] = "";

        return InstallResult.Success(mapping);
    }

    private static bool IsArchive(string path)
    {
        var ext = Path.GetExtension(path);
        return ext is ".zip" or ".7z" or ".rar" or ".tar";
    }
}
