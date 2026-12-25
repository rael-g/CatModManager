using System;
using System.IO;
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
    /// <param name="dataPath">The data directory of the application.</param>
    public static void Move(string dataPath, ILogService log)
    {
        var settings = Path.Combine(dataPath, "settings");
        foreach (var (old, current) in RenamedPlugins.Ids)
            Rename(Path.Combine(settings, old + ".json"), Path.Combine(settings, current + ".json"), log);
    }

    private static void Rename(string from, string to, ILogService log)
    {
        if (!File.Exists(from)) return;
        if (File.Exists(to))
        {
            log.Log($"[Plugins] '{from}' is left as it is: '{to}' already exists");
            return;
        }

        try { new FileMover().Move(from, to); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogError($"[Plugins] Could not rename '{from}' to '{to}'", ex);
        }
    }
}
