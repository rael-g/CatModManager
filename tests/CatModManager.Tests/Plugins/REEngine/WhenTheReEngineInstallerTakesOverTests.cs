using System;
using System.Collections.Generic;
using CatModManager.PluginSdk;
using CmmPlugin.REEngine.Installers;
using CmmPlugin.REEngine.Services;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Plugins.REEngine;

/// <summary>
/// Which archives the plugin takes away from the install dialog.
///
/// An installer claiming an archive skips the dialog entirely, so the user never gets to say which
/// folder is the mod root. Claiming everything meant that on an RE Engine game the question was
/// never asked, and a heuristic here answered it — including for archives it had nothing to say
/// about.
/// </summary>
public class WhenTheReEngineInstallerTakesOverTests
{
    private readonly IArchiveExtractor _extractor = Substitute.For<IArchiveExtractor>();
    private readonly ReEngineModInstaller _installer;

    public WhenTheReEngineInstallerTakesOverTests()
    {
        var state = Substitute.For<IModManagerState>();
        state.GameExecutablePath.Returns("/games/re4/re4.exe");
        state.DataFolderPath.Returns("/games/re4");

        _installer = new ReEngineModInstaller(state, _extractor, Substitute.For<IPluginLogger>());
    }

    private void ArchiveHolds(params string[] entries) =>
        _extractor.GetFileList("mod.zip").Returns(entries);

    [Fact]
    public void SeveralVariantsAreTakenOver()
    {
        ArchiveHolds("Blue/modinfo.ini", "Blue/re_chunk.pak",
                     "Red/modinfo.ini",  "Red/re_chunk.pak");

        Assert.True(_installer.CanInstall("mod.zip"));
    }

    /// <summary>
    /// One folder with a modinfo.ini is a mod packed inside a folder, not a choice between versions.
    /// Which folder is the mod root is the dialog's question.
    /// </summary>
    [Fact]
    public void ASingleVariantFolderIsLeftToTheDialog()
    {
        ArchiveHolds("CoolMod/modinfo.ini", "CoolMod/re_chunk.pak");

        Assert.False(_installer.CanInstall("mod.zip"));
    }

    /// <summary>
    /// A readme beside the mod folder is ordinary, and nothing here treats it specially — the
    /// archive simply is not a variant archive, like every other shape that is not one.
    /// </summary>
    [Fact]
    public void AReadmeBesideTheModIsNotSpecial()
    {
        ArchiveHolds("readme.txt", "CoolMod/re_chunk.pak", "CoolMod/natives/file.tex");

        Assert.False(_installer.CanInstall("mod.zip"));
    }

    [Fact]
    public void LooseFilesAtTheRootAreLeftToTheDialog()
    {
        ArchiveHolds("natives/stm/file.tex", "re_chunk.pak");

        Assert.False(_installer.CanInstall("mod.zip"));
    }

    /// <summary>
    /// An archive that cannot be read is not one to take over. Failing here would fail the install
    /// with no dialog, where declining lets the ordinary path report it.
    /// </summary>
    [Fact]
    public void AnUnreadableArchiveIsNotTakenOver()
    {
        _extractor.GetFileList("mod.zip").Returns(_ => throw new InvalidOperationException("broken"));

        Assert.False(_installer.CanInstall("mod.zip"));
    }

    [Fact]
    public void SomethingThatIsNotAnArchiveIsNotTakenOver()
    {
        Assert.False(_installer.CanInstall("mod.txt"));
    }

    /// <summary>
    /// The folders are offered in a fixed order, so the same archive does not present its variants
    /// differently from one run to the next.
    /// </summary>
    [Fact]
    public void VariantsAreOfferedInAStableOrder()
    {
        var folders = ReEngineVariants.FoldersIn(new List<string>
        {
            "Zebra/modinfo.ini", "Alpha/modinfo.ini", "Mango/modinfo.ini",
        });

        Assert.Equal(["Alpha", "Mango", "Zebra"], folders);
    }

    /// <summary>Archives written by Windows tools separate with backslashes.</summary>
    [Fact]
    public void BackslashSeparatedEntriesAreReadTheSameWay()
    {
        ArchiveHolds(@"Blue\modinfo.ini", @"Red\modinfo.ini");

        Assert.True(_installer.CanInstall("mod.zip"));
    }

    /// <summary>
    /// Archives zipped from inside their own folder name every entry <c>./something</c>. Read
    /// literally, every variant shares one top-level folder called "." and the archive stops looking
    /// like a variant archive at all.
    /// </summary>
    [Fact]
    public void EntriesPrefixedWithTheCurrentDirectoryAreReadTheSameWay()
    {
        ArchiveHolds("./Blue/modinfo.ini", "./Red/modinfo.ini");

        Assert.True(_installer.CanInstall("mod.zip"));
    }

    /// <summary>
    /// The same prefix on a mod that is not a variant archive must not invent a folder named "." for
    /// it either.
    /// </summary>
    [Fact]
    public void TheCurrentDirectoryIsNeverAVariantFolder()
    {
        var folders = ReEngineVariants.FoldersIn(new List<string>
        {
            "./modinfo.ini", "./reframework/autorun/mod.lua", "./thumbnail.png",
        });

        Assert.Empty(folders);
    }
}
