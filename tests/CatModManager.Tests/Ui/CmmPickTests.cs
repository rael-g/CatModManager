using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CatModManager.Theme;
using Xunit;

namespace CatModManager.Tests.Ui;

/// <summary>
/// Asking for a file or a folder. Fourteen call sites each opened the dialog themselves, and only
/// two of them said where it should open — the rest landed wherever the desktop happened to be.
/// </summary>
public class CmmPickTests
{
    [Fact]
    public void TheFirstCandidateThatExistsIsWhereTheDialogOpens()
    {
        var real = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Equal(real, CmmPick.FirstExisting(real, Path.Combine(real, "nope")));
            Assert.Equal(real, CmmPick.FirstExisting(Path.Combine(real, "nope"), real));
        }
        finally { Directory.Delete(real); }
    }

    /// <summary>
    /// A setting the user never filled in is passed as-is rather than guarded at every call site,
    /// so nothing about it may throw.
    /// </summary>
    [Fact]
    public void CandidatesThatAreBlankOrGoneLeaveTheDialogToDecide()
    {
        Assert.Null(CmmPick.FirstExisting(null, "", "/nowhere/at/all"));
        Assert.Null(CmmPick.FirstExisting());
    }

    /// <summary>
    /// The rule, pinned. A picker opened by hand is one that forgets to say where it starts, which
    /// is the defect that was in twelve of the fourteen.
    /// </summary>
    [Fact]
    public void NoSourceFileOpensAPickerOnItsOwn()
    {
        var byHand = new Regex(@"Open(File|Folder)PickerAsync", RegexOptions.Compiled);

        var offenders = Directory
            .EnumerateFiles(ProjectRoot("src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) != "CmmPick.cs")
            .Where(f => byHand.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(ProjectRoot(""), f))
            .ToList();

        Assert.True(offenders.Count == 0,
            "Files and folders are asked for through CmmPick, which knows where to start. Offenders:\n  "
            + string.Join("\n  ", offenders));
    }

    private static string ProjectRoot(string under)
    {
        var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CatModManager.slnx")))
            dir = dir.Parent;

        return Path.Combine(dir?.FullName ?? throw new Exception("Could not find project root"), under);
    }
}
