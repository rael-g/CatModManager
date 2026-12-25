using System;
using System.Collections.Generic;
using CatModManager.ApiCheck;

namespace CatModManager.Tests.Tools;

public class ApiCheckTests
{
    /// <summary>With LF endings however this file was checked out.</summary>
    private static readonly string Recorded = """
        version 0.1.0
        dependency Avalonia 12.1.2
        dependency CommunityToolkit.Mvvm 8.4.2
        type Sdk.IFromCmm | interface
          must System.Void Do()
        type Sdk.IFromPlugins | interface
          must System.Void Do()
        type Sdk.Thing | sealed class
          no System.Int32 Count()

        """.ReplaceLineEndings("\n");

    private static readonly HashSet<string> Plugins = ["Sdk.IFromPlugins"];

    private static ApiSurface Current(Func<string, string> change, string version = "0.1.0") =>
        ApiSurface.Parse(change(Recorded).Replace("version 0.1.0", "version " + version));

    private static (bool Passed, IReadOnlyList<string> Says, string? Record) Check(
        ApiSurface current, bool update = false, string? recorded = null) =>
        ApiCheckCommand.Run(recorded ?? Recorded, current, Plugins, [], update);

    private static Func<string, string> AddingTo(string type, string member) =>
        recorded => recorded.Replace($"type {type} | interface\n", $"type {type} | interface\n  {member}\n");

    [Fact]
    public void TheRecordedApiPasses() => Assert.True(Check(Current(r => r)).Passed);

    [Fact]
    public void ARemovedMemberFailsSayingWhatAndWhatToDo()
    {
        var (passed, says, _) = Check(Current(r => r.Replace("  no System.Int32 Count()\n", "")));

        Assert.False(passed);
        Assert.Contains("  Sdk.Thing: removed or changed: System.Int32 Count()", says);
        Assert.Contains("to 0.2.0", says[^1]);
    }

    [Fact]
    public void AChangedSignatureFails() =>
        Assert.False(Check(Current(r => r.Replace("Count()", "Count(System.Int32)"))).Passed);

    [Fact]
    public void AnInterfaceCmmImplementsMayGainMembers() =>
        Assert.True(Check(Current(AddingTo("Sdk.IFromCmm", "must System.Void More()"))).Passed);

    [Fact]
    public void AnInterfacePluginsImplementMayNotGainAMemberTheyWouldHaveToWrite()
    {
        var (passed, says, _) = Check(Current(AddingTo("Sdk.IFromPlugins", "must System.Void More()")));

        Assert.False(passed);
        Assert.Contains("without a default implementation: System.Void More()", says[1]);
    }

    [Fact]
    public void AnInterfacePluginsImplementMayGainAMemberWithADefaultImplementation() =>
        Assert.True(Check(Current(AddingTo("Sdk.IFromPlugins", "may System.Void More()"))).Passed);

    [Fact]
    public void AnotherMajorVersionOfAvaloniaFails() =>
        Assert.False(Check(Current(r => r.Replace("Avalonia 12.1.2", "Avalonia 13.0.0"))).Passed);

    [Fact]
    public void AnotherMajorVersionOfAnyOtherSharedLibraryFails() =>
        Assert.False(Check(Current(r => r.Replace("Mvvm 8.4.2", "Mvvm 9.0.0"))).Passed);

    [Fact]
    public void ALibraryNoLongerSharedFails() =>
        Assert.False(Check(Current(r => r.Replace("dependency CommunityToolkit.Mvvm 8.4.2\n", ""))).Passed);

    [Theory]
    [InlineData("0.2.0")]
    [InlineData("1.0.0")]
    public void ARaisedVersionAllowsTheBreak(string version) =>
        Assert.True(Check(Current(r => r.Replace("Count()", "Total()"), version)).Passed);

    [Fact]
    public void AThirdNumberDoesNotAllowIt() =>
        Assert.False(Check(Current(r => r.Replace("Count()", "Total()"), "0.1.1")).Passed);

    [Fact]
    public void UpdatingRecordsTheCurrentApiWhichThenPasses()
    {
        var current = Current(r => r.Replace("Count()", "Total()"), "0.2.0");

        var (_, _, record) = Check(current, update: true);

        Assert.Equal(current.Write(), record);
        Assert.True(Check(current, recorded: record!).Passed);
    }

    [Fact]
    public void UpdatingDoesNotRecordABreakTheVersionDoesNotTell()
    {
        var (passed, _, record) = Check(Current(r => r.Replace("Count()", "Total()")), update: true);

        Assert.False(passed);
        Assert.Null(record);
    }

    private interface ISome
    {
        void Required();
        int Optional() => 0;
    }

    [Fact]
    public void ReadingTellsAMemberWithADefaultImplementationApart()
    {
        var surface = new ApiSurface(new Version(0, 1, 0));

        ApiReader.Add(surface, [typeof(ISome)]);

        var members = surface.Types[ApiReader.Name(typeof(ISome))].Members;
        Assert.Equal(Overriding.Must, members["System.Void Required()"]);
        Assert.Equal(Overriding.May, members["System.Int32 Optional()"]);
    }

    private static (bool Passed, IReadOnlyList<string> Says, string? Record) Publishing(
        ApiSurface current, string? recorded) =>
        ApiCheckCommand.Run(recorded, current, Plugins, [], update: false, published: true);

    [Fact]
    public void PublishingTheRecordedApiPasses()
    {
        var current = Current(r => r);

        Assert.True(Publishing(current, current.Write()).Passed);
        Assert.True(Publishing(current, current.Write().Replace("\n", "\r\n")).Passed);
    }

    [Fact]
    public void PublishingAnApiThatOnlyAddsToTheRecordedOneFails()
    {
        var (passed, says, record) = Publishing(
            Current(AddingTo("Sdk.IFromCmm", "must System.Void More()")), Current(r => r).Write());

        Assert.False(passed);
        Assert.Contains("eng/api.sh --update", says[^1]);
        Assert.Null(record);
    }

    [Fact]
    public void PublishingWithNothingRecordedFails() => Assert.False(Publishing(Current(r => r), null).Passed);
}
