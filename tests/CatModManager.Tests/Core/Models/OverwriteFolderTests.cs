using System;
using System.IO;
using CatModManager.Core.Models;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Models;

public class OverwriteFolderTests
{
    [Fact]
    public void AProfileNamedWithAColonGetsAFolderNtfsTakes()
        => Assert.DoesNotContain(':', OverwriteFolder.NameFor("GTA IV: The Complete Edition", "exe"));
}

[Integration]
public class OverwriteFolderOnDiskTests
{
    [Fact]
    public void AFolderCreatedUnderTheOldNameKeepsBeingUsed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows never allowed the old name.");

        string mods = Path.Combine(Path.GetTempPath(), "cmm-overwrite-" + Guid.NewGuid().ToString("N"));
        string legacy = Path.Combine(mods, "[overwrite] GTA IV: TCE — exe");
        Directory.CreateDirectory(legacy);
        try
        {
            Assert.Equal(legacy, OverwriteFolder.PathFor(mods, "GTA IV: TCE", "exe"));
        }
        finally { Directory.Delete(mods, true); }
    }
}
