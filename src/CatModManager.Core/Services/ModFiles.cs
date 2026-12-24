using System.IO;

namespace CatModManager.Core.Services;

/// <summary>The paths install data keeps: relative to a mod's folder, backslash-separated.</summary>
internal static class ModFiles
{
    public static string FullPath(string modFolder, string path) =>
        Path.Combine(modFolder, path.Replace('\\', Path.DirectorySeparatorChar));
}
