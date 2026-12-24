using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CmmPlugin.NexusMods;

internal static class NexusFileName
{
    /// <summary>
    /// <c>Mod Name-modId-version-fileId.ext</c>. The URL of some files is an opaque UUID, and the
    /// installed mod's folder is named after the archive. Both ids are needed because variants of
    /// one mod can share a version.
    /// </summary>
    public static string For(string modName, int modId, int fileId, string version, string downloadUrl)
    {
        string urlName = Path.GetFileName(new Uri(downloadUrl).LocalPath);
        string ext     = Path.GetExtension(urlName);
        if (string.IsNullOrEmpty(ext)) ext = ".zip";

        string name = Sanitize(modName);
        if (string.IsNullOrWhiteSpace(name))
        {
            string fallback = Sanitize(Path.GetFileNameWithoutExtension(urlName));
            name = string.IsNullOrWhiteSpace(fallback) ? $"nexus_mod_{modId}" : fallback;
        }

        var parts = new List<string> { name };
        if (modId > 0) parts.Add(modId.ToString());
        string safeVersion = Sanitize(version);
        if (!string.IsNullOrWhiteSpace(safeVersion)) parts.Add(safeVersion);
        if (fileId > 0) parts.Add(fileId.ToString());

        return string.Join('-', parts) + ext;
    }

    private static string Sanitize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var cleaned = new string(value
            .Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)
            .ToArray());

        return cleaned.Trim().Trim('.', '-', '_');
    }
}
