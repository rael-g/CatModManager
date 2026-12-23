using System;
using System.Collections.Generic;
using System.IO;

namespace CatModManager.PluginSdk;

/// <summary>
/// Recognises a game from the executables a plugin knows, keyed by file name without extension
/// ("SkyrimSE", "re2"). The configured executable is tried by name first; it can be a launcher or a
/// wrapper script, so the game folder and then the executable's own folder are searched for any
/// known <c>.exe</c>.
/// </summary>
public sealed class KnownExecutables<TGame>(IReadOnlyDictionary<string, TGame> byStem) where TGame : class
{
    private readonly Dictionary<string, TGame> _byStem = new(byStem, StringComparer.OrdinalIgnoreCase);

    /// <param name="fileExists">Defaults to <see cref="File.Exists(string)"/>.</param>
    public TGame? Find(string? executablePath, string? gameFolder, Func<string, bool>? fileExists = null)
    {
        if (!string.IsNullOrEmpty(executablePath)
            && _byStem.TryGetValue(Path.GetFileNameWithoutExtension(executablePath), out var byName))
            return byName;

        fileExists ??= File.Exists;
        return InFolder(gameFolder, fileExists) ?? InFolder(ExecutableFolder(executablePath), fileExists);
    }

    /// <summary>The folder holding <paramref name="executablePath"/>, or null when it names none.</summary>
    public static string? ExecutableFolder(string? executablePath) =>
        string.IsNullOrEmpty(executablePath) ? null : Path.GetDirectoryName(executablePath);

    private TGame? InFolder(string? dir, Func<string, bool> fileExists)
    {
        if (string.IsNullOrEmpty(dir)) return null;

        foreach (var (stem, game) in _byStem)
            if (fileExists(Path.Combine(dir, stem + ".exe")))
                return game;

        return null;
    }
}
