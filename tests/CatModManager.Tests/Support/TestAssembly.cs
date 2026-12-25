using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;

namespace CatModManager.Tests.Support;

public static class TestAssembly
{
    public static MemoryStream Build(string name, Version version, params (Type Attribute, string Value)[] attributes)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = version }, typeof(object).Assembly);
        foreach (var (attribute, value) in attributes)
            assembly.SetCustomAttribute(new CustomAttributeBuilder(attribute.GetConstructor([typeof(string)])!, [value]));
        assembly.DefineDynamicModule(name);

        var stream = new MemoryStream();
        assembly.Save(stream);
        stream.Position = 0;
        return stream;
    }
}
