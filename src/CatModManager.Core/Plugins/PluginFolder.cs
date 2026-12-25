using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CatModManager.Core.Plugins;

/// <summary>Reads a folder holding one plugin, without loading anything.</summary>
internal static class PluginFolder
{
    /// <returns>The path of <c>id.dll</c> in the folder, whatever its casing, or null.</returns>
    public static string? MainAssembly(string folder, string id) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).FirstOrDefault(
                file => string.Equals(Path.GetFileName(file), id + ".dll", StringComparison.OrdinalIgnoreCase))
            : null;

    /// <summary>How many classes of the assembly implement <c>ICmmPlugin</c>.</summary>
    public static int PluginClasses(string dll)
    {
        var libraries = Directory.EnumerateFiles(Path.GetDirectoryName(dll)!, "*.dll")
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase);
        using var types = new PluginSdk.Build.PluginTypes(libraries!);
        return types.In(dll).Count;
    }

    /// <summary>Checks that the folder holds the plugin <paramref name="id"/> and that it can load here.</summary>
    /// <exception cref="PluginInstallException">It does not.</exception>
    public static PluginAssemblyMetadata Check(string folder, string id, HostVersions host)
    {
        var dll = MainAssembly(folder, id) ?? throw new PluginInstallException($"It holds no {id}.dll.");
        try
        {
            var metadata = PluginAssemblyMetadata.Read(dll);
            if (!string.Equals(metadata.Id, id, StringComparison.OrdinalIgnoreCase))
                throw new PluginInstallException($"{id}.dll is the assembly '{metadata.Id}', not '{id}'.");

            var classes = PluginClasses(dll);
            if (classes != 1)
                throw new PluginInstallException($"A plugin has one class implementing ICmmPlugin, and {id} has {classes}.");

            return host.Problem(dll) is { } problem ? throw new PluginInstallException(problem + ".") : metadata;
        }
        catch (BadImageFormatException ex)
        {
            throw new PluginInstallException($"{id}.dll is not a .NET assembly.", ex);
        }
        catch (Exception ex) when (ex is not (PluginInstallException or OutOfMemoryException))
        {
            throw new PluginInstallException($"{id}.dll could not be read: {ex.Message}", ex);
        }
    }
}
