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

    private static bool IsExported(MetadataReader reader, TypeDefinition type)
    {
        // Bounded, since nothing keeps a file from nesting a type in itself.
        for (var depth = 0; depth <= reader.TypeDefinitions.Count; depth++)
        {
            switch (type.Attributes & TypeAttributes.VisibilityMask)
            {
                case TypeAttributes.Public: return true;
                case TypeAttributes.NestedPublic: type = reader.GetTypeDefinition(type.GetDeclaringType()); break;
                default: return false;
            }
        }
        return false;
    }

    /// <summary>
    /// Walks what the type derives from and implements without recursing: a file may declare a circle,
    /// or a chain deep enough to overflow the stack.
    /// </summary>
    private bool IsPlugin(MetadataReader first, EntityHandle of)
    {
        var pending = new Stack<(MetadataReader Reader, EntityHandle Handle)>();
        var seen = new HashSet<(MetadataReader, EntityHandle)>();
        pending.Push((first, of));

        while (pending.Count > 0)
        {
            var (reader, handle) = pending.Pop();
            if (handle.IsNil || !seen.Add((reader, handle))) continue;

            switch (handle.Kind)
            {
                case HandleKind.TypeDefinition:
                    var type = reader.GetTypeDefinition((TypeDefinitionHandle)handle);
                    pending.Push((reader, type.BaseType));
                    foreach (var i in type.GetInterfaceImplementations())
                        pending.Push((reader, reader.GetInterfaceImplementation(i).Interface));
                    break;

                case HandleKind.TypeSpecification:
                    var signature = reader.GetBlobReader(
                        reader.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
                    if (signature.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) break;
                    signature.ReadCompressedInteger();
                    pending.Push((reader, signature.ReadTypeHandle()));
                    break;

                default:
                    var reference = reader.GetTypeReference((TypeReferenceHandle)handle);
                    var name = reader.GetString(reference.Name);
                    var space = reader.GetString(reference.Namespace);
                    if (space == "CatModManager.PluginSdk" && name == "ICmmPlugin") return true;
                    foreach (var found in Definitions(reader, reference, space, name)) pending.Push(found);
                    break;
            }
        }
        return false;
    }

    private IEnumerable<(MetadataReader, EntityHandle)> Definitions(
        MetadataReader reader, TypeReference reference, string space, string name)
    {
        if (reference.ResolutionScope.Kind != HandleKind.AssemblyReference) yield break;

        var assembly = reader.GetString(
            reader.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope).Name);
        if (SdkAssemblies.Contains(assembly) || !libraries.TryGetValue(assembly, out var path)) yield break;

        var other = Read(path);
        foreach (var handle in other.TypeDefinitions)
        {
            var type = other.GetTypeDefinition(handle);
            if (other.GetString(type.Name) == name && other.GetString(type.Namespace) == space)
                yield return (other, handle);
        }
    }
}
