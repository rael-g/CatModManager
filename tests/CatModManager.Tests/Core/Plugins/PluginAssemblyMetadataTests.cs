using System;
using System.IO;
using System.Reflection;
using CatModManager.Core.Plugins;
using CatModManager.Tests.Support;

namespace CatModManager.Tests.Core.Plugins;

public class PluginAssemblyMetadataTests
{
    [Fact]
    public void IdentityComesFromTheAssemblyAndItsAttributes()
    {
        using var assembly = TestAssembly.Build("Some.Plugin", new Version(2, 1, 0, 0),
            (typeof(AssemblyTitleAttribute), "Some Plugin"),
            (typeof(AssemblyInformationalVersionAttribute), "2.1.0-beta.1+0123abc"),
            (typeof(AssemblyCompanyAttribute), "Somebody"));

        var metadata = PluginAssemblyMetadata.Read(assembly);

        Assert.Equal(
            new PluginAssemblyMetadata("Some.Plugin", "Some Plugin", "2.1.0-beta.1", "Somebody", SdkVersion: null),
            metadata);
    }

    [Fact]
    public void AnAssemblyThatDeclaresNothingGetsItsNameAndVersion()
    {
        using var assembly = TestAssembly.Build("Bare.Plugin", new Version(1, 2, 3, 0));

        var metadata = PluginAssemblyMetadata.Read(assembly);

        Assert.Equal(new PluginAssemblyMetadata("Bare.Plugin", "Bare.Plugin", "1.2.3", "", SdkVersion: null), metadata);
    }

    [Fact]
    public void WhatIsNotAnAssemblyIsRefused()
    {
        using var file = new MemoryStream(new byte[512]);

        Assert.Throws<BadImageFormatException>(() => PluginAssemblyMetadata.Read(file));
    }
}
