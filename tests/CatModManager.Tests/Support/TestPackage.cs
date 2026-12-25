using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Support;

/// <summary>A plugin package written for one test: a real assembly in a real zip, never run.</summary>
public sealed record TestPackage(string Id, string Version = "1.0.0")
{
    public string PackageType { get; init; } = "CmmPlugin";
    public string[] Dependencies { get; init; } = ["CatModManager.PluginSdk"];
    public string? NuspecVersion { get; init; }
    public string? NuspecId { get; init; }
    public int Plugins { get; init; } = 1;

    /// <summary>A version of the SDK other than the real one to have been built against.</summary>
    public Version? Sdk { get; init; }

    /// <summary>A shared library the assembly has a field of.</summary>
    public (string Name, Version Version)? Uses { get; init; }

    public IReadOnlyList<(string Path, string Content)> Extra { get; init; } = [];

    /// <summary>A DLL to pack as it is, instead of the one <see cref="Dll"/> would make.</summary>
    public byte[]? Binary { get; init; }

    public byte[] Dll()
    {
        if (Binary != null) return Binary;

        var assembly = new PersistedAssemblyBuilder(
            new AssemblyName(Id) { Version = new Version(Version.Split('-')[0]) }, typeof(object).Assembly);
        foreach (var (attribute, value) in new[]
        {
            (typeof(AssemblyInformationalVersionAttribute), Version),
            (typeof(AssemblyTitleAttribute), Id + " title"),
            (typeof(AssemblyCompanyAttribute), "Somebody"),
        })
            assembly.SetCustomAttribute(new CustomAttributeBuilder(attribute.GetConstructor([typeof(string)])!, [value]));

        var module = assembly.DefineDynamicModule(Id);
        var contract = Sdk == null
            ? typeof(ICmmPlugin)
            : Stub("CatModManager.PluginSdk", Sdk, "CatModManager.PluginSdk.ICmmPlugin", isInterface: true);

        for (var i = 0; i < Plugins; i++)
        {
            var type = module.DefineType($"{Id}.Plugin{i}", TypeAttributes.Public | TypeAttributes.Class);
            type.AddInterfaceImplementation(contract);
            if (Uses is { } used)
                type.DefineField("used", Stub(used.Name, used.Version, "Shared.Type", isInterface: false), FieldAttributes.Public);
            type.CreateType();
        }

        var stream = new MemoryStream();
        assembly.Save(stream);
        return stream.ToArray();
    }

    private static Type Stub(string assemblyName, Version version, string typeName, bool isInterface)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName(assemblyName) { Version = version }, AssemblyBuilderAccess.RunAndCollect);
        var type = assembly.DefineDynamicModule(assemblyName).DefineType(typeName,
            isInterface ? TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract : TypeAttributes.Public);
        return type.CreateType();
    }

    public string Nuspec() => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
          <metadata>
            <id>{NuspecId ?? Id}</id>
            <version>{NuspecVersion ?? Version}</version>
            <packageTypes><packageType name="{PackageType}" /></packageTypes>
            <dependencies><group targetFramework="net10.0">
              {string.Concat(Dependencies.Select(d => $"<dependency id=\"{d}\" version=\"0.1.0\" />"))}
            </group></dependencies>
          </metadata>
        </package>
        """;

    public string Write(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{Guid.NewGuid():N}.nupkg");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        void Add(string name, byte[] content)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(content);
        }

        Add(Id + ".nuspec", Encoding.UTF8.GetBytes(Nuspec()));
        Add($"plugin/{Id}.dll", Dll());
        foreach (var (name, content) in Extra) Add(name, Encoding.UTF8.GetBytes(content));
        return path;
    }
}
