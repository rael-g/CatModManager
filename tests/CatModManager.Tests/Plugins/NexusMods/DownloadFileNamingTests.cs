using CmmPlugin.NexusMods;
using Xunit;

namespace CatModManager.Tests.Plugins.NexusMods;

/// <summary>
/// The saved archive's name becomes the installed mod's folder name, so an unreadable download name
/// leaves an unidentifiable mods folder behind — and for some files Nexus serves an opaque UUID
/// path, which taken as the name gives a folder called "150cdeff-9d30-4a7f-95c3-22918ef8d281".
/// </summary>
public class DownloadFileNamingTests
{
    private static string Name(string modName, string url, int modId = 3444, int fileId = 99, string version = "1.3") =>
        NexusFileName.For(modName, modId, fileId, version, url);

    [Fact]
    public void UsesApiMetadata_InsteadOfAnOpaqueCdnName()
    {
        string name = Name("StarUI HUD", "https://cdn.nexusmods.com/150cdeff-9d30-4a7f-95c3-22918ef8d281.7z");

        Assert.Equal("StarUI HUD-3444-1.3-99.7z", name);
    }

    [Fact]
    public void KeepsTheArchiveExtensionFromTheUrl()
    {
        Assert.EndsWith(".rar", Name("Some Mod", "https://cdn/x/file.rar"));
    }

    [Fact]
    public void FallsBackToZip_WhenTheUrlCarriesNoExtension()
    {
        Assert.EndsWith(".zip", Name("Some Mod", "https://cdn/x/abcdef"));
    }

    [Fact]
    public void StripsCharactersTheFilesystemRejects()
    {
        string name = Name("Bad/Name: v2", "https://cdn/x/f.7z");

        Assert.DoesNotContain('/', name);
        Assert.StartsWith("Bad_Name", name);
    }

    [Fact]
    public void StripsWhatAWindowsDiskRejects_OnAnyOs()
    {
        string name = Name("Edition: 2 <final>?", "https://cdn/x/f.7z");

        Assert.Equal("Edition_ 2 _final-3444-1.3-99.7z", name);
    }

    [Fact]
    public void FallsBackToTheUrlName_WhenTheApiGaveNoModName()
    {
        string name = Name("", "https://cdn.nexusmods.com/original-name.7z", modId: 0, fileId: 0, version: "");

        Assert.Equal("original-name.7z", name);
    }

    [Fact]
    public void SameFileTwice_ProducesTheSamePath_SoRedownloadOverwrites()
    {
        var a = Name("Mod", "https://cdn/x/aaa.7z");
        var b = Name("Mod", "https://cdn/x/bbb.7z");

        Assert.Equal(a, b);
    }

    [Fact]
    public void VariantsOfOneModAtTheSameVersion_DoNotCollide()
    {
        var a = Name("Mod", "https://cdn/x/a.7z", fileId: 1);
        var b = Name("Mod", "https://cdn/x/a.7z", fileId: 2);

        Assert.NotEqual(a, b);
    }
}
