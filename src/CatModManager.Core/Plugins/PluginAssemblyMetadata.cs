using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace CatModManager.Core.Plugins;

/// <summary>Who a plugin is, as its DLL declares it. Reading it runs nothing of the plugin.</summary>
/// <param name="Id">The assembly name, which is also the id of its package and of its folder.</param>
/// <param name="Name">The assembly title, or <paramref name="Id"/> when it has none.</param>
/// <param name="Version">The package version, without build metadata.</param>
/// <param name="Author">The assembly company, or empty.</param>
/// <param name="SdkVersion">
/// The version of the plugin SDK it was built against, or null when it does not reference it.
/// </param>
public sealed record PluginAssemblyMetadata(
    string Id, string Name, string Version, string Author, Version? SdkVersion)
{
    private const string SdkAssembly = "CatModManager.PluginSdk";

    /// <exception cref="BadImageFormatException">The file is not a .NET assembly.</exception>
    public static PluginAssemblyMetadata Read(string dllPath)
    {
        using var file = File.OpenRead(dllPath);
        return Read(file);
    }

    /// <inheritdoc cref="Read(string)"/>
    public static PluginAssemblyMetadata Read(Stream assembly)
    {
        using var image = new PEReader(assembly, PEStreamOptions.LeaveOpen);
        if (!image.HasMetadata) throw new BadImageFormatException("Not a .NET assembly.");

        var reader = image.GetMetadataReader();
        if (!reader.IsAssembly) throw new BadImageFormatException("Not a .NET assembly.");

        var definition = reader.GetAssemblyDefinition();
        var id = reader.GetString(definition.Name);
        var sdk = reader.AssemblyReferences
            .Select(reader.GetAssemblyReference)
            .Where(r => reader.StringComparer.Equals(r.Name, SdkAssembly))
            .Select(r => r.Version)
            .FirstOrDefault();

        return new PluginAssemblyMetadata(
            id,
            Attribute<AssemblyTitleAttribute>(reader, definition) ?? id,
            Attribute<AssemblyInformationalVersionAttribute>(reader, definition)?.Split('+')[0]
                ?? definition.Version.ToString(3),
            Attribute<AssemblyCompanyAttribute>(reader, definition) ?? "",
            sdk);
    }

    private static string? Attribute<T>(MetadataReader reader, AssemblyDefinition assembly) where T : Attribute
    {
        foreach (var handle in assembly.GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;

            var type = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            if (type.Kind != HandleKind.TypeReference
                || !reader.StringComparer.Equals(reader.GetTypeReference((TypeReferenceHandle)type).Name, typeof(T).Name))
                continue;

            var value = reader.GetBlobReader(attribute.Value);
            value.ReadUInt16();
            var text = value.ReadSerializedString();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        return null;
    }
}
