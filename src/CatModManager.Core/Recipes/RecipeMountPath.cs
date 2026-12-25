using System;
using System.IO;
using System.Linq;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>How a mount point is told apart between two machines: by its path in the game folder.</summary>
public static class RecipeMountPath
{
    /// <returns>The path as <see cref="RecipeMountPoint.Path"/> writes it, or null when outside the game.</returns>
    public static string? InGame(MountPointDef mountPoint, string gameFolder)
    {
        var path = Environment.ExpandEnvironmentVariables(mountPoint.Path ?? "").Replace('\\', '/');
        var root = gameFolder.Replace('\\', '/').TrimEnd('/');

        if (Path.IsPathRooted(path) || (path.Length > 1 && path[1] == ':'))
        {
            if (root.Length == 0 || !(path + "/").StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
                return null;
            path = path[root.Length..];
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(s => s != ".").ToList();
        return segments.Contains("..") ? null : string.Join('/', segments);
    }
}
