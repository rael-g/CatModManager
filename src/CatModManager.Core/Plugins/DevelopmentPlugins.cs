using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CatModManager.Core.Services;

namespace CatModManager.Core.Plugins;

/// <summary>Finds the plugins in development, which load from where their projects build them.</summary>
public static class DevelopmentPlugins
{
    /// <summary>Names folders of plugins in development, separated as in <c>PATH</c>.</summary>
    public const string Variable = "CMM_DEV_PLUGINS";

    /// <summary>The file the build of CMM from source writes next to it, a folder on each line.</summary>
    public const string BuildFile = "dev-plugins.txt";

    /// <returns>
    /// The folders <paramref name="variable"/> names, or, when it is not set at all, those of the
    /// development build in <paramref name="applicationFolder"/>.
    /// </returns>
    public static IReadOnlyList<string> Folders(string? variable, string applicationFolder)
    {
        if (variable != null)
            return variable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        var file = Path.Combine(applicationFolder, BuildFile);
        return File.Exists(file)
            ? File.ReadAllLines(file).Where(line => !string.IsNullOrWhiteSpace(line)).ToList()
            : [];
    }

    public static IReadOnlyList<DevelopmentPlugin> In(IReadOnlyList<string> folders, ILogService log)
    {
        var found = new List<DevelopmentPlugin>();
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder))
            {
                log.Log($"[Plugins] {Variable} names '{folder}', which is not there.");
                continue;
            }

            var before = found.Count;
            foreach (var dll in Directory.GetFiles(folder, "*.dll").Order(StringComparer.Ordinal))
            {
                var id = Path.GetFileNameWithoutExtension(dll);
                if (SharedLibraries.Assemblies.Contains(id)) continue;

                try
                {
                    if (PluginFolder.PluginClasses(dll) > 0)
                        found.Add(new DevelopmentPlugin(
                            id, Path.GetFullPath(dll),
                            "built " + File.GetLastWriteTimeUtc(dll).Ticks.ToString(CultureInfo.InvariantCulture)));
                }
                catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or IOException)
                {
                    // A native library, or a file being written: neither is a plugin to load now.
                }
            }
            if (found.Count == before) log.Log($"[Plugins] There is no plugin in '{folder}'.");
        }
        return found;
    }
}
