using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace CatModManager.Tests.Support;

/// <summary>
/// Reads the test sources and checks that the <c>integration</c> category still describes them.
///
/// A category written by hand is a comment: it is true when typed and stops being true at the first
/// refactor, and nothing complains. This is what complains — the classification is re-derived from
/// the code on every run, and disagreeing with the attribute fails the build.
/// </summary>
public class TestCategoriesAreDeclaredTests
{
    /// <summary>
    /// What counts as leaving memory. Widening this list is expected; it is the one place that has
    /// to be edited when a new way of reaching disk or a database shows up in a test.
    /// </summary>
    private static readonly Regex ReachesOutside = new(
        @"GetTempPath|TempPathService|TestDataHome|Sqlite|Directory\.CreateDirectory|" +
        @"File\.WriteAll|new FileStream|ZipArchive|Process\.Start",
        RegexOptions.Compiled);

    private static readonly Regex HasTests = new(@"\[(Fact|Theory|UnixFact|WindowsFact)", RegexOptions.Compiled);

    [Fact]
    public void EveryTestThatLeavesMemorySaysSo()
    {
        var wrong = TestSources()
            .Where(f => HasTests.IsMatch(f.Text) && ReachesOutside.IsMatch(f.Text))
            .Where(f => !f.Text.Contains("[Integration]"))
            .Select(f => f.Name)
            .ToList();

        Assert.Empty(wrong);
    }

    [Fact]
    public void NothingClaimsToLeaveMemoryWithoutDoingIt()
    {
        var wrong = TestSources()
            .Where(f => f.Text.Contains("[Integration]") && !ReachesOutside.IsMatch(f.Text))
            .Select(f => f.Name)
            .ToList();

        Assert.Empty(wrong);
    }

    private static (string Name, string Text)[] TestSources()
    {
        var root = ProjectRoot();
        return Directory
            .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                     && Path.GetFileName(p) != nameof(TestCategoriesAreDeclaredTests) + ".cs")
            .Select(p => (Path.GetRelativePath(root, p), File.ReadAllText(p)))
            .ToArray();
    }

    private static string ProjectRoot()
    {
        var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CatModManager.Tests.csproj")))
            dir = dir.Parent;

        return dir?.FullName ?? throw new InvalidOperationException("Could not find the test project root");
    }
}
