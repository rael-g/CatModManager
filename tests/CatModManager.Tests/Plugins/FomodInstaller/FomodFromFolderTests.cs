using CatModManager.Tests.Support;
using System;
using System.IO;
using System.Linq;
using Xunit;
using CatModManager.PluginSdk;
using CmmPlugin.FomodInstaller.Parser;

namespace CatModManager.Tests.Plugins.FomodInstaller;

/// <summary>
/// A mod extracted by hand is still a FOMOD, and reading it goes through the same parser the
/// archive path uses.
/// </summary>
[Integration]
public class FomodFromFolderTests : IDisposable
{
    private readonly string _modFolder;

    public FomodFromFolderTests()
    {
        _modFolder = Path.Combine(Path.GetTempPath(), "FomodFolder_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_modFolder, "fomod"));
        File.WriteAllText(Path.Combine(_modFolder, "fomod", "ModuleConfig.xml"), @"
<config>
    <moduleName>Extracted Mod</moduleName>
    <requiredInstallFiles>
        <folder source=""base\Textures"" destination=""Textures""/>
    </requiredInstallFiles>
</config>");
    }

    [Fact]
    public void AFolderHoldingAModuleConfigIsRecognisedAsAFomod() =>
        Assert.True(FomodParser.IsFomod(_modFolder, new FolderArchiveExtractor()));

    [Fact]
    public void TheConfigIsReadFromTheFolderTheSameWayItIsReadFromAnArchive()
    {
        var config = FomodParser.Parse(_modFolder, new FolderArchiveExtractor());

        Assert.Equal("Extracted Mod", config.ModuleName);
        Assert.Equal("base/Textures", Assert.Single(config.RequiredInstallFiles).Source);
    }

    /// <summary>Entries come back relative to the folder, spelled the way the interface promises.</summary>
    [Fact]
    public void TheFileListIsRelativeAndUsesBackslashes()
    {
        var files = new FolderArchiveExtractor().GetFileList(_modFolder);

        Assert.Equal(@"fomod\ModuleConfig.xml", Assert.Single(files));
    }

    /// <summary>A folder that is not a FOMOD must not claim to be one, or every folder gets a wizard.</summary>
    [Fact]
    public void AFolderWithoutAModuleConfigIsNotAFomod()
    {
        string plain = Path.Combine(_modFolder, "plain");
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "mesh.nif"), "");

        Assert.False(FomodParser.IsFomod(plain, new FolderArchiveExtractor()));
    }

    public void Dispose()
    {
        try { Directory.Delete(_modFolder, true); } catch { }
    }
}
