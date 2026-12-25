using System;
using System.Collections.Generic;
using System.IO;
using CatModManager.PluginSdk;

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
        var (urlName, ext) = Parts(downloadUrl);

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

    /// <summary><c>Name-rRevision.ext</c>.</summary>
    public static string ForCollection(string name, int revision, string downloadUrl)
    {
        var safe = Sanitize(name);
        return $"{(safe.Length > 0 ? safe : "collection")}-r{revision}{Parts(downloadUrl).Extension}";
    }

    private static (string Name, string Extension) Parts(string downloadUrl)
    {
        var name = Path.GetFileName(new Uri(downloadUrl).LocalPath);
        var extension = Path.GetExtension(name);
        return (name, string.IsNullOrEmpty(extension) ? ".zip" : extension);
    }

    private static string Sanitize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var cleaned = PortableFileName.Clean(value);

        return cleaned.Trim().Trim('.', '-', '_');
    }
}
