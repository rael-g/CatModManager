namespace CatModManager.PluginSdk;

/// <summary>A file size as the user reads it.</summary>
public static class FileSize
{
    /// <summary>"512 B", or one decimal at most in KB, MB, GB or TB of 1024, in the current culture.</summary>
    public static string Text(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double n = bytes;
        int u = 0;
        while (n >= 1024 && u < units.Length - 1) { n /= 1024; u++; }
        return u == 0 ? $"{bytes} B" : $"{n:0.#} {units[u]}";
    }
}
