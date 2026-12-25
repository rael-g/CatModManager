using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace CatModManager.Core.Plugins;

/// <summary>
/// Where one plugin is loaded: the shared libraries come from the application, and everything else
/// from the folder of the plugin, also when the application has it.
/// </summary>
public sealed class PluginLoadContext(string dll)
    : AssemblyLoadContext(Path.GetFileNameWithoutExtension(dll))
{
    private readonly AssemblyDependencyResolver _resolver = new(dll);
    private readonly string _folder = Path.GetDirectoryName(dll)!;

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (SharedLibraries.Assemblies.Contains(assemblyName.Name!)) return null;

        if (_resolver.ResolveAssemblyToPath(assemblyName) is { } resolved) return LoadFromAssemblyPath(resolved);

        var beside = Path.Combine(_folder, assemblyName.Name + ".dll");
        return assemblyName.CultureName is null or "" && File.Exists(beside) ? LoadFromAssemblyPath(beside) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) =>
        _resolver.ResolveUnmanagedDllToPath(unmanagedDllName) is { } path ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
}
