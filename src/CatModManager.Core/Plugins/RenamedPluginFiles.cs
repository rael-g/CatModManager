using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CatModManager.Core.Services;
using CatModManager.VirtualFileSystem;

namespace CatModManager.Core.Plugins;

/// <summary>
/// Renames what is kept on disk under the old id of a plugin. It is safe to run again after being
/// cut short anywhere, and replaces nothing: what is already under the new name stays, and so does
/// its old counterpart.
/// </summary>
public static class RenamedPluginFiles
{
    private static readonly string[] SqliteSidecars = ["-journal", "-wal", "-shm"];

    /// <param name="dataPath">The data directory of the application.</param>
    public static void Move(string dataPath, ILogService log)
    {
        var settings = Path.Combine(dataPath, "settings");
        foreach (var (old, current) in RenamedPlugins.Ids)
            Rename(Path.Combine(settings, old + ".json"), Path.Combine(settings, current + ".json"), log);

        var plugins = Path.Combine(dataPath, "plugins");
        Rename(Path.Combine(plugins, "nexusmods"), Path.Combine(plugins, "CmmPlugin.NexusMods"), log);
        Rename(Path.Combine(dataPath, "save_backups"),
            Path.Combine(plugins, "CmmPlugin.SaveManager", "save_backups"), log);
    }

    private static void Rename(string from, string to, ILogService log)
    {
        try
        {
            if (Directory.Exists(from)) RenameFolder(from, to, log);
            else if (File.Exists(from)) RenameFile(from, to, log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogError($"[Plugins] Could not rename '{from}' to '{to}'", ex);
        }
    }

    private static void RenameFile(string from, string to, ILogService log)
    {
        if (Path.Exists(to))
        {
            log.Log($"[Plugins] '{from}' is left as it is: '{to}' already exists");
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        new FileMover().Move(from, to);
    }

    private static void RenameFolder(string from, string to, ILogService log)
    {
        if (!Path.Exists(to))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            new FileMover().Move(from, to);
            return;
        }
        if (!Directory.Exists(to))
        {
            log.Log($"[Plugins] '{from}' is left as it is: '{to}' already exists");
            return;
        }

        foreach (var entry in SidecarsFirst(Directory.GetFileSystemEntries(from)))
        {
            var name = Path.GetFileName(entry);
            var database = DatabaseOf(name);
            if (database != null && Path.Exists(Path.Combine(to, database))) continue;
            Rename(entry, Path.Combine(to, name), log);
        }
        if (!Directory.EnumerateFileSystemEntries(from).Any()) Directory.Delete(from);
    }

    /// <summary>
    /// A database is moved after the files SQLite keeps beside it, so that none of them ever ends up
    /// beside another database.
    /// </summary>
    private static IEnumerable<string> SidecarsFirst(IEnumerable<string> entries) =>
        entries.OrderBy(e => DatabaseOf(Path.GetFileName(e)) == null);

    private static string? DatabaseOf(string name)
    {
        var suffix = Array.Find(SqliteSidecars, s => name.EndsWith(s, StringComparison.Ordinal));
        return suffix == null ? null : name[..^suffix.Length];
    }
}
