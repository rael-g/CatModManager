using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace CatModManager.PluginSdk.Build;

/// <summary>Finds the plugins of an assembly without loading it.</summary>
/// <param name="libraries">The path of each library a base class or interface may come from, by name.</param>
internal sealed class PluginTypes(IReadOnlyDictionary<string, string> libraries) : IDisposable
{
    public static readonly IReadOnlyList<string> SdkAssemblies =
        ["CatModManager.PluginSdk", "CatModManager.Theme", "CatModManager.Capabilities"];

    private readonly Dictionary<string, PEReader> _open = [];

    public void Dispose()
    {
        foreach (var image in _open.Values) image.Dispose();
    }

    /// <returns>The exported classes that implement <c>ICmmPlugin</c>.</returns>
    public IReadOnlyList<string> In(string path)
    {
        var reader = Read(path);
        return reader.TypeDefinitions
            .Where(handle =>
            {
                var type = reader.GetTypeDefinition(handle);
                return (type.Attributes & (TypeAttributes.Abstract | TypeAttributes.Interface)) == 0
                    && IsExported(reader, type) && IsPlugin(reader, handle);
            })
            .Select(handle => reader.GetString(reader.GetTypeDefinition(handle).Name))
            .ToList();
    }

    private MetadataReader Read(string path)
    {
        if (!_open.TryGetValue(path, out var image)) _open[path] = image = new PEReader(File.OpenRead(path));
        return image.GetMetadataReader();
    }

    private static bool IsExported(MetadataReader reader, TypeDefinition type) =>
        (type.Attributes & TypeAttributes.VisibilityMask) switch
        {
            TypeAttributes.Public => true,
            TypeAttributes.NestedPublic => IsExported(reader, reader.GetTypeDefinition(type.GetDeclaringType())),
            _ => false,
        };

    private bool IsPlugin(MetadataReader reader, EntityHandle handle)
    {
        if (handle.IsNil) return false;

        switch (handle.Kind)
        {
            case HandleKind.TypeDefinition:
                var type = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
                return IsPlugin(reader, type.BaseType) || type.GetInterfaceImplementations()
                    .Any(i => IsPlugin(reader, reader.GetInterfaceImplementation(i).Interface));

            case HandleKind.TypeSpecification:
                var signature = reader.GetBlobReader(
                    reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return false;
                signature.ReadCompressedInteger();
                return IsPlugin(reader, signature.ReadTypeHandle());

            default:
                return IsPlugin(reader, reader.GetTypeReference((TypeReferenceHandle)handle));
        }
    }

    private bool IsPlugin(MetadataReader reader, TypeReference reference)
    {
        var name = reader.GetString(reference.Name);
        var space = reader.GetString(reference.Namespace);
        if (space == "CatModManager.PluginSdk" && name == "ICmmPlugin") return true;
        if (reference.ResolutionScope.Kind != HandleKind.AssemblyReference) return false;

        var assembly = reader.GetString(
            reader.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope).Name);
        if (SdkAssemblies.Contains(assembly) || !libraries.TryGetValue(assembly, out var path)) return false;

        var other = Read(path);
        return other.TypeDefinitions.Any(handle =>
        {
            var type = other.GetTypeDefinition(handle);
            return other.GetString(type.Name) == name && other.GetString(type.Namespace) == space
                && IsPlugin(other, handle);
        });
    }
}
