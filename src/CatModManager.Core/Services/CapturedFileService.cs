using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>Moves entries out of the capture folder. See <see cref="ICapturedFileService"/>.</summary>
public class CapturedFileService : ICapturedFileService
{
    private readonly IFileDecisionMemory _memory;
    private readonly ILogService         _log;

    public CapturedFileService(IFileDecisionMemory memory, ILogService log)
    {
        _memory = memory;
        _log    = log;
    }

    public Task<OperationResult<string>> PromoteAsync(
        string captureFolder, string relPath, string modsFolder, string modName) => Task.Run(() =>
    {
        if (Resolve(captureFolder, relPath) is not { } source)
            return OperationResult<string>.Failure($"'{relPath}' is not in the capture folder.");

        if (!Exists(source))
            return OperationResult<string>.Failure($"'{relPath}' is no longer there.");

        string name = SanitizeName(modName);
        if (name.Length == 0)
            return OperationResult<string>.Failure("A mod needs a name.");

        string modRoot = Path.Combine(modsFolder, name);
        if (Directory.Exists(modRoot) || File.Exists(modRoot))
            return OperationResult<string>.Failure($"'{name}' already exists in the mods folder.");

        // Below the mod root exactly as it sat below the capture folder, which is what makes the
        // new mod deploy to the path the file was taken from.
        string destination = Path.Combine(modRoot, FileDecisionSet.Normalize(relPath));

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Move(source, destination);
        }
        catch (Exception ex)
        {
            try { if (Directory.Exists(modRoot)) Directory.Delete(modRoot, true); } catch { }
            _log.LogError($"[VFS] Could not promote '{relPath}' into the mod '{name}'", ex);
            return OperationResult<string>.Failure($"Could not promote '{relPath}': {ex.Message}", ex);
        }

        EmptyFolders.PruneAbove(captureFolder, [source]);
        _log.Log($"[VFS] '{relPath}' was promoted out of the capture folder into the mod '{name}'.");

        return OperationResult<string>.Success(modRoot);
    });

    public async Task<OperationResult> ReturnToOriginAsync(
        long gameId, string captureFolder, string relPath, string mountPointPath)
    {
        if (Resolve(captureFolder, relPath) is not { } source)
            return OperationResult.Failure($"'{relPath}' is not in the capture folder.");

        if (Resolve(mountPointPath, relPath) is not { } destination)
            return OperationResult.Failure($"'{relPath}' does not name a place in the game folder.");

        if (!Exists(source))
            return OperationResult.Failure($"'{relPath}' is no longer there.");

        if (Exists(destination))
            return OperationResult.Failure(
                $"'{relPath}' is already in the game folder. Unmount first, or look at what is there.");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Move(source, destination);
        }
        catch (Exception ex)
        {
            _log.LogError($"[VFS] Could not return '{relPath}' to the game folder", ex);
            return OperationResult.Failure($"Could not return '{relPath}': {ex.Message}", ex);
        }

        // Without this the next unmount reads the same rule and takes the file straight back.
        await _memory.ForgetAsync(gameId, relPath);

        EmptyFolders.PruneAbove(captureFolder, [source]);
        _log.Log($"[VFS] '{relPath}' went back to the game folder, and the rule that captured it " +
                 "was forgotten.");

        return OperationResult.Success();
    }

    /// <summary>
    /// The absolute path of an entry, or null when the relative path climbs out of the folder it is
    /// supposed to be relative to.
    /// </summary>
    private static string? Resolve(string root, string relPath)
    {
        string normalized = FileDecisionSet.Normalize(relPath);
        if (normalized.Length == 0) return null;

        string full = Path.GetFullPath(Path.Combine(root, normalized));
        string stop = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;

        return full.StartsWith(stop, StringComparison.Ordinal) ? full : null;
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    /// <summary>
    /// A move that also works when the two ends are on different filesystems, which the mods folder
    /// and the game folder routinely are.
    /// </summary>
    private static void Move(string source, string destination)
    {
        try
        {
            if (Directory.Exists(source)) Directory.Move(source, destination);
            else                          File.Move(source, destination);
            return;
        }
        catch (IOException) { }

        if (Directory.Exists(source))
        {
            CopyTree(source, destination);
            Directory.Delete(source, true);
        }
        else
        {
            File.Copy(source, destination);
            File.Delete(source);
        }
    }

    private static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));

        foreach (var dir in Directory.GetDirectories(source))
            CopyTree(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }

    private static string SanitizeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }
}
