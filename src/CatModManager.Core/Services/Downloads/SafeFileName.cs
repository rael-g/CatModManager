using System;
using System.IO;
using System.Linq;
using System.Text;

namespace CatModManager.Core.Services.Downloads;

/// <summary>Reduces a name from outside to a file name every disk accepts.</summary>
public static class SafeFileName
{
    private const int MaxBytes = 200;
    private const string Forbidden = "<>:\"/\\|?*";
    private const string Fallback = "download";

    private static readonly string[] Devices =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    public static string From(string? name)
    {
        var last = (name ?? "").Split('/', '\\').LastOrDefault() ?? "";
        var clean = new string(last.Select(c => char.IsControl(c) || Forbidden.Contains(c) ? '_' : c).ToArray())
            .Trim().TrimEnd('.', ' ').TrimStart('.');

        if (clean.Length == 0) return Fallback;

        if (Devices.Contains(clean.Split('.')[0], StringComparer.OrdinalIgnoreCase)) clean = "_" + clean;

        return Shorten(clean);
    }

    /// <summary>The same name with a number before the extension.</summary>
    public static string Numbered(string fileName, int number) =>
        $"{Path.GetFileNameWithoutExtension(fileName)} ({number}){Path.GetExtension(fileName)}";

    private static string Shorten(string name)
    {
        var extension = Path.GetExtension(name);
        if (Encoding.UTF8.GetByteCount(extension) > MaxBytes / 2) extension = "";
        var stem = name[..^extension.Length];

        while (Encoding.UTF8.GetByteCount(stem + extension) > MaxBytes)
            stem = stem[..^(char.IsLowSurrogate(stem[^1]) ? 2 : 1)];

        return stem + extension;
    }
}
