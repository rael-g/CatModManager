using System;
using System.Collections.Generic;
using System.IO;
using CatModManager.PluginSdk;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Services;

public class ModManagementService : IModManagementService
{
    private readonly IFileService _fileService;
    private readonly ILogService _logService;
    private readonly IArchiveExtractor _extractor;

    public ModManagementService(IFileService fileService, ILogService logService, IArchiveExtractor extractor)
    {
        _fileService = fileService;
        _logService = logService;
        _extractor = extractor;
    }

    public async Task<string> InstallModAsync(
        string sourcePath,
        string targetBaseDir,
        string? overrideTargetPath = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (!_fileService.FileExists(sourcePath) && !_fileService.DirectoryExists(sourcePath))
            throw new FileNotFoundException($"Source not found: {sourcePath}");

        _fileService.CreateDirectory(targetBaseDir);

        if (_fileService.DirectoryExists(sourcePath))
        {
            // Trimmed first: the folder picker hands back a trailing separator, and GetFileName then
            // returns "" instead of the folder's name.
            string folderName = Path.GetFileName(Path.TrimEndingDirectorySeparator(sourcePath));
            string finalPath = overrideTargetPath ?? GetUniquePath(targetBaseDir, folderName);
            _fileService.CopyDirectory(sourcePath, finalPath);
            _logService.Log($"Mod installed from folder: {folderName} → {finalPath}");
            return finalPath;
        }

        string modName = Path.GetFileNameWithoutExtension(sourcePath);
        string targetPath = overrideTargetPath ?? GetUniquePath(targetBaseDir, modName);

        using var workspace = new TempWorkspace(targetBaseDir);
        try
        {
            await _extractor.ExtractAsync(sourcePath, workspace.Path, progress, ct);
            _fileService.MoveDirectory(workspace.Path, targetPath);
            _logService.Log($"Mod installed from archive: {modName} → {targetPath}");
            return targetPath;
        }
        catch (OperationCanceledException)
        {
            _logService.Log($"Installation cancelled for: {modName}");
            return string.Empty;
        }
        catch (Exception ex)
        {
            _logService.LogError($"Failed to install mod: {modName}", ex);
            throw;
        }
    }

    /// <summary>An archive-relative path spelled the way this filesystem spells one.</summary>
    private static string Native(string path) =>
        path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    public async Task<string> InstallModFromMappingAsync(
        string archivePath,
        string modName,
        string targetBaseDir,
        Dictionary<string, string> fileMapping,
        string? overrideTargetPath = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        _fileService.CreateDirectory(targetBaseDir);
        string targetPath = overrideTargetPath ?? GetUniquePath(targetBaseDir, modName);

        using var workspace = new TempWorkspace(targetBaseDir);
        try
        {
            // A folder is already extracted, and copying it to a workspace first would only duplicate
            // it on disk to read the same files from a different place.
            bool fromFolder = _fileService.DirectoryExists(archivePath);
            string sourceRoot = fromFolder ? archivePath : workspace.Path;

            if (!fromFolder)
                await _extractor.ExtractAsync(archivePath, workspace.Path, progress, ct);

            _fileService.CreateDirectory(targetPath);
            foreach (var mapping in fileMapping)
            {
                // Mapping paths are archive paths, and archives separate with '\'. On Linux that is a
                // legal character in a file name, so combining one unchanged looks for an entry
                // literally called "MyMod\Data" — which exists nowhere, and skips silently.
                string sourceInTemp = Path.Combine(sourceRoot, Native(mapping.Key));
                string destInTarget = Path.Combine(targetPath, Native(mapping.Value));

                if (File.Exists(sourceInTemp))
                {
                    _fileService.CreateDirectory(Path.GetDirectoryName(destInTarget)!);
                    _fileService.CopyFile(sourceInTemp, destInTarget, true);
                }
                else if (Directory.Exists(sourceInTemp))
                {
                    _fileService.CopyDirectory(sourceInTemp, destInTarget);
                }
            }

            _logService.Log($"Mod installed via mapping: {modName} → {targetPath}");
            return targetPath;
        }
        catch (Exception ex)
        {
            _logService.LogError($"Failed to install mapped mod: {modName}", ex);
            throw;
        }
    }

    public async Task<string> InstallModToRootAsync(
        string archivePath,
        string modName,
        string targetBaseDir,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        _fileService.CreateDirectory(targetBaseDir);
        string targetPath = GetUniquePath(targetBaseDir, modName);
        string extractDir = Path.Combine(targetPath, "Root");

        using var workspace = new TempWorkspace(targetBaseDir);
        try
        {
            await _extractor.ExtractAsync(archivePath, workspace.Path, progress, ct);
            _fileService.CreateDirectory(targetPath);
            _fileService.MoveDirectory(workspace.Path, extractDir);
            
            _logService.Log($"Mod installed to Root: {modName} → {targetPath}");
            return targetPath;
        }
        catch (Exception ex)
        {
            _logService.LogError($"Failed to install root mod: {modName}", ex);
            throw;
        }
    }

    private string GetUniquePath(string baseDir, string name)
    {
        // Path.Combine(baseDir, "") is baseDir, so a blank name means the mods root itself — and
        // since the root always exists, the dedupe suffix below would answer with a sibling
        // "mods (1)". Better a mod called "Mod" than a second mods root.
        if (string.IsNullOrWhiteSpace(name)) name = "Mod";

        string path = Path.Combine(baseDir, name);
        if (!Directory.Exists(path)) return path;

        int i = 1;
        while (Directory.Exists($"{path} ({i})")) i++;
        return $"{path} ({i})";
    }
}
