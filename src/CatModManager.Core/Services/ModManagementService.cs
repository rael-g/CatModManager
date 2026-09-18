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
        FileMapping fileMapping,
        string? overrideTargetPath = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        _fileService.CreateDirectory(targetBaseDir);
        string targetPath = overrideTargetPath ?? GetUniquePath(targetBaseDir, modName);

        using var workspace = new TempWorkspace(targetBaseDir);
        try
        {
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
                string sourceInTemp = Path.Combine(sourceRoot, Native(mapping.Source));
                string destInTarget = Path.Combine(targetPath, Native(mapping.Destination));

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

    /// <summary>
    /// A folder name the filesystem will take, from a name the user or a mod page chose.
    ///
    /// Separators are the reason this exists and not only the illegal characters: "Armour / Weapons"
    /// is an ordinary mod name, and combined unchanged it installs into a subfolder of a folder
    /// nobody asked for.
    ///
    /// Never empty: <c>Path.Combine(baseDir, "")</c> is <c>baseDir</c>, so a name that cleans away to
    /// nothing would make the mods root itself the mod's folder. Better a mod called "Mod".
    /// </summary>
    internal static string SafeFolderName(string name)
    {
        var rejected = Path.GetInvalidFileNameChars().Concat(['/', '\\']).ToArray();

        string cleaned = new string(name.Select(c => rejected.Contains(c) ? ' ' : c).ToArray())
            .Trim()
            .Trim('.');

        return string.IsNullOrWhiteSpace(cleaned) ? "Mod" : cleaned;
    }

    private string GetUniquePath(string baseDir, string name)
    {
        name = SafeFolderName(name);

        string path = Path.Combine(baseDir, name);
        if (!Directory.Exists(path)) return path;

        int i = 1;
        while (Directory.Exists($"{path} ({i})")) i++;
        return $"{path} ({i})";
    }
}
