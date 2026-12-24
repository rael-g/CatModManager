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

    /// <summary>An archive-relative path spelled the way this filesystem spells one.</summary>
    private static string Native(string path) =>
        path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    private static string FromNoRoot(string path) => path.TrimStart('\\', '/');

    /// <exception cref="InvalidDataException">The path leaves <paramref name="root"/>.</exception>
    private static string Inside(string root, string relative)
    {
        // Mapping paths are archive paths, and archives separate with '\', which on Linux is a legal
        // character in a file name. One written from the root would replace the folder when combined.
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var full = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(Path.Combine(fullRoot, Native(relative).TrimStart(Path.DirectorySeparatorChar))));

        if (full != fullRoot && !full.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException($"'{relative}' leads outside the folder it belongs in.");

        return full;
    }

    public Task<string> InstallModFromMappingAsync(
        string archivePath,
        string modName,
        string targetBaseDir,
        FileMapping fileMapping,
        string? overrideTargetPath = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default,
        ICollection<FileMove>? copied = null,
        bool keepSpelling = false) =>
        CopyAsync(archivePath, modName, targetBaseDir, fileMapping, overrideTargetPath, progress, ct, copied,
                  keepSpelling);

    /// <summary>
    /// Installs a recorded result again, with no installer, as a new mod. The package has to hold
    /// every source of it.
    /// </summary>
    /// <returns>The folder of the mod.</returns>
    /// <exception cref="InvalidDataException">
    /// A source is not in the package, or a move leaves its folder. No mod is left behind.
    /// </exception>
    public Task<string> RepeatAsync(
        string packagePath,
        string modName,
        string targetBaseDir,
        IReadOnlyList<FileMove> result,
        IProgress<double>? progress = null,
        CancellationToken ct = default) =>
        RepeatAsync([(packagePath, result)], modName, targetBaseDir, progress, ct);

    /// <summary>The same for a mod joined from several packages, given in the order it was.</summary>
    public async Task<string> RepeatAsync(
        IReadOnlyList<(string Package, IReadOnlyList<FileMove> Result)> packages,
        string modName,
        string targetBaseDir,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        string folder = GetUniquePath(targetBaseDir, modName);
        try
        {
            foreach (var (package, result) in packages)
            {
                var copied = new List<FileMove>();
                await CopyAsync(package, modName, targetBaseDir, result, folder, progress, ct, copied, false);
                if (copied.Count == result.Count) continue;

                var found = copied.Select(m => m.Source).ToHashSet();
                var missing = result.Select(m => FromNoRoot(m.Source)).First(source => !found.Contains(source));
                throw new InvalidDataException($"'{Path.GetFileName(package)}' does not hold '{missing}'.");
            }
        }
        catch
        {
            _fileService.DeleteDirectory(folder, true);
            throw;
        }

        return folder;
    }

    private async Task<string> CopyAsync(
        string archivePath,
        string modName,
        string targetBaseDir,
        IReadOnlyList<FileMove> result,
        string? overrideTargetPath,
        IProgress<double>? progress,
        CancellationToken ct,
        ICollection<FileMove>? copied,
        bool keepSpelling)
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

            var moves = result
                .Select(m => (Move: m, From: Inside(sourceRoot, m.Source), To: Inside(targetPath, m.Destination)))
                .ToList();

            _fileService.CreateDirectory(targetPath);
            string Spelled(string path) => keepSpelling ? AsSpelledIn(targetPath, path) : path;

            foreach (var (move, sourceInTemp, destInTarget) in moves)
            {
                foreach (var (file, destination) in FilesOf(sourceInTemp, destInTarget, Spelled))
                {
                    _fileService.CreateDirectory(Path.GetDirectoryName(destination)!);
                    _fileService.CopyFile(file, destination, true);
                    copied?.Add(new FileMove(Relative(sourceRoot, file), Relative(targetPath, destination)));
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

    private static string Relative(string root, string path) =>
        Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '\\');

    /// <summary>
    /// Each file a move copies and where to, creating the folders of a moved folder. A source that
    /// is not there has none.
    /// </summary>
    private IEnumerable<(string File, string Destination)> FilesOf(
        string source, string destination, Func<string, string> spelled)
    {
        if (File.Exists(source)) return [(source, spelled(destination))];
        if (!Directory.Exists(source)) return [];

        string Rebase(string path) => spelled(Path.Combine(destination, Path.GetRelativePath(source, path)));

        _fileService.CreateDirectory(spelled(destination));
        foreach (var folder in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            _fileService.CreateDirectory(Rebase(folder));

        return Directory.GetFiles(source, "*", SearchOption.AllDirectories).Select(file => (file, Rebase(file)));
    }

    /// <summary>
    /// <paramref name="path"/>, with each part that differs only in case from what is in
    /// <paramref name="root"/> spelled as it is there.
    /// </summary>
    private static string AsSpelledIn(string root, string path)
    {
        var spelled = root;
        foreach (var part in Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar))
        {
            var exact = Path.Combine(spelled, part);
            spelled = part == "." ? spelled
                : Path.Exists(exact) || !Directory.Exists(spelled) ? exact
                : Directory.EnumerateFileSystemEntries(spelled)
                      .Where(entry => string.Equals(Path.GetFileName(entry), part, StringComparison.OrdinalIgnoreCase))
                      .Order(StringComparer.Ordinal)
                      .FirstOrDefault() ?? exact;
        }
        return spelled;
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
        string cleaned = PortableFileName.Clean(name, ' ')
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
