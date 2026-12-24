using System;

namespace CmmPlugin.NexusMods;

/// <summary>How a Nexus file is named in the download list: the path of its nxm link.</summary>
internal static class NexusReference
{
    public static string Mod(string domain, int modId, int fileId) =>
        $"{domain.ToLowerInvariant()}/mods/{modId}/files/{fileId}";

    public static string Collection(string domain, string slug, int revision) =>
        $"{domain.ToLowerInvariant()}/collections/{slug}/revisions/{revision}";

    /// <summary>A file of the old list that is not a mod file, such as a collection archive.</summary>
    public static string Archive(string fileName) => $"archive/{fileName}";

    public static bool TryMod(string reference, out string domain, out int modId, out int fileId)
    {
        var parts = reference.Split('/');
        domain = parts[0];
        modId = fileId = 0;
        return parts is [_, "mods", _, "files", _] &&
               int.TryParse(parts[2], out modId) && int.TryParse(parts[4], out fileId) &&
               modId > 0 && fileId > 0;
    }

    public static bool TryCollection(string reference, out string domain, out string slug, out int revision)
    {
        var parts = reference.Split('/');
        domain = parts[0];
        slug = "";
        revision = 0;
        if (parts is not [_, "collections", _, "revisions", _] || !int.TryParse(parts[4], out revision)) return false;

        slug = parts[2];
        return true;
    }

    public static string? Domain(string reference) =>
        TryMod(reference, out var domain, out _, out _) || TryCollection(reference, out domain, out _, out _)
            ? domain
            : null;
}
