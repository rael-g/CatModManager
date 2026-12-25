using System.Globalization;
using System.Reflection;
using CatModManager.PluginSdk;

namespace CatModManager.ApiCheck;

/// <summary>Reads the public API of loaded types.</summary>
public static class ApiReader
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    public static void Add(ApiSurface surface, IEnumerable<Type> types)
    {
        foreach (var type in types) surface.Types[Name(type)] = Read(type);
    }

    public static string Name(Type type)
    {
        if (type.IsByRef) return Name(type.GetElementType()!) + "&";
        if (type.IsPointer) return Name(type.GetElementType()!) + "*";
        if (type.IsArray)
            return $"{Name(type.GetElementType()!)}[{new string(',', type.GetArrayRank() - 1)}]";
        if (type.IsGenericParameter) return type.Name;
        if (type.IsConstructedGenericType)
            return $"{type.GetGenericTypeDefinition().FullName}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>";
        return type.FullName ?? type.Name;
    }

    private static ApiType Read(Type type)
    {
        var read = new ApiType(Declaration(type));

        if (!type.IsEnum)
        {
            if (type.BaseType is { } parent && parent != typeof(object) && parent != typeof(ValueType))
                read.Bases.Add(Name(parent));
            foreach (var implemented in type.GetInterfaces().Where(i => i.IsPublic || i.IsNestedPublic))
                read.Bases.Add(Name(implemented));
        }

        foreach (var field in type.GetFields(Declared))
        {
            if (field.IsSpecialName || !Seen(type, field.IsPublic, field.IsFamily || field.IsFamilyOrAssembly))
                continue;

            var kind = field.IsLiteral ? "const " : (field.IsStatic ? "static " : "") + (field.IsInitOnly ? "readonly " : "");
            var value = field.IsLiteral
                ? " = " + Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture)?.ReplaceLineEndings(" ")
                : "";
            read.Members[$"{kind}{Name(field.FieldType)} {field.Name}{value}"] = Overriding.No;
        }

        foreach (var method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
        {
            if (!Seen(type, method.IsPublic, method.IsFamily || method.IsFamilyOrAssembly)) continue;

            read.Members[Signature(method)] = method switch
            {
                { IsAbstract: true } => Overriding.Must,
                { IsVirtual: true, IsFinal: false } when !type.IsSealed => Overriding.May,
                _ => Overriding.No,
            };
        }

        return read;
    }

    private static bool Seen(Type type, bool isPublic, bool isProtected) => isPublic || isProtected && !type.IsSealed;

    private static string Declaration(Type type)
    {
        var kind = type switch
        {
            { IsInterface: true } => "interface",
            { IsEnum: true } => "enum " + Name(Enum.GetUnderlyingType(type)),
            { IsValueType: true } => "struct",
            { IsAbstract: true, IsSealed: true } => "static class",
            { IsSealed: true } => typeof(Delegate).IsAssignableFrom(type) ? "delegate" : "sealed class",
            { IsAbstract: true } => "abstract class",
            _ => "class",
        };
        return kind + Constraints(type.IsGenericTypeDefinition ? type.GetGenericArguments() : []);
    }

    private static string Signature(MethodBase method)
    {
        var generic = method.IsGenericMethodDefinition ? method.GetGenericArguments() : [];
        var arity = generic.Length > 0 ? $"<{string.Join(", ", generic.Select(g => g.Name))}>" : "";
        var parameters = string.Join(", ", method.GetParameters().Select(p =>
            p.ParameterType.IsByRef
                ? (p.IsOut ? "out " : p.IsIn ? "in " : "ref ") + Name(p.ParameterType.GetElementType()!)
                : Name(p.ParameterType)));
        var returned = method is MethodInfo info ? Name(info.ReturnType) + " " : "";
        return $"{(method.IsStatic ? "static " : "")}{returned}{method.Name}{arity}({parameters}){Constraints(generic)}";
    }

    private static string Constraints(Type[] parameters) => string.Concat(parameters.Select(parameter =>
    {
        var flags = parameter.GenericParameterAttributes & GenericParameterAttributes.SpecialConstraintMask;
        var asked = parameter.GetGenericParameterConstraints().Select(Name).Order(StringComparer.Ordinal).ToList();
        if (flags != GenericParameterAttributes.None) asked.Add(flags.ToString().Replace(",", ""));
        return asked.Count > 0 ? $" where {parameter.Name} : {string.Join(", ", asked)}" : "";
    }));

    /// <summary>The API of the three assemblies of the SDK as they are built.</summary>
    /// <returns>The surface, the interfaces plugins implement and those that say nothing.</returns>
    public static (ApiSurface Surface, IReadOnlySet<string> PluginsImplement, IReadOnlyList<string> Unmarked) Sdk()
    {
        var sdk = typeof(ICmmPlugin).Assembly;
        var types = new[] { sdk, typeof(Theme.CmmHandler).Assembly, typeof(Capabilities.ListReorder).Assembly }
            .SelectMany(a => a.GetExportedTypes())
            .Where(t => t.Namespace?.StartsWith("CatModManager.", StringComparison.Ordinal) == true)
            .ToList();

        var version = sdk.GetName().Version!;
        var surface = new ApiSurface(new Version(version.Major, version.Minor, version.Build));
        var avalonia = typeof(Avalonia.AvaloniaObject).Assembly.GetName().Version!;
        surface.Dependencies["Avalonia"] = new Version(avalonia.Major, avalonia.Minor, avalonia.Build);
        Add(surface, types);

        var interfaces = types.Where(t => t.IsInterface)
            .Select(t => (Name: Name(t), Mark: t.GetCustomAttribute<ImplementedByAttribute>()?.Side))
            .ToList();
        return (surface,
            interfaces.Where(i => i.Mark != ImplementedBy.Cmm).Select(i => i.Name).ToHashSet(StringComparer.Ordinal),
            interfaces.Where(i => i.Mark == null).Select(i => i.Name).ToList());
    }
}
