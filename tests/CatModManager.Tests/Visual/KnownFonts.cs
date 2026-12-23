using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CatModManager.Tests.Pictures;

/// <summary>Limits the fonts the tests can draw with to the ones listed in <c>eng/fonts.conf</c>.</summary>
internal static class KnownFonts
{
    [ModuleInitializer]
    internal static void Use()
    {
        if (!OperatingSystem.IsLinux()) return;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "eng", "fonts.conf")))
            dir = dir.Parent;

        // Environment.SetEnvironmentVariable is not seen by native libraries, and fontconfig is one.
        if (dir != null) SetNativeVariable("FONTCONFIG_FILE", Path.Combine(dir.FullName, "eng", "fonts.conf"), 1);
    }

    [DllImport("libc", EntryPoint = "setenv")]
    private static extern int SetNativeVariable(string name, string value, int overwrite);
}
