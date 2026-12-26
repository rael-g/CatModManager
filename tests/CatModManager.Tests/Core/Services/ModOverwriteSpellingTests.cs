using System;
using System.IO;
using System.Linq;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// A disk that ignores case answers for a spelling it does not hold, and an update still has to leave
/// the new one.
/// </summary>
[Integration]
public sealed class ModOverwriteSpellingTests : IDisposable
{
    private readonly string _mod = Directory.CreateTempSubdirectory("cmm-spelling-").FullName;

    public ModOverwriteSpellingTests()
    {
        Directory.CreateDirectory(Path.Combine(_mod, "Meshes"));
        File.WriteAllText(Path.Combine(_mod, "Meshes", "Case.nif"), "old");
    }

    public void Dispose() => Directory.Delete(_mod, true);

    [Fact]
    public void AnUpdateRenamesWhatTheDiskAnswersForUnderAnotherSpelling()
    {
        var overwrite = new ModOverwrite(
            _mod, new OverMod("Mod", [], Update: true, "Mod.zip"), new MockLogService(), null, IgnoringCase);

        overwrite.Destination(Path.Combine(_mod, "meshes", "case.nif"));

        Assert.Equal(
            ["meshes", "case.nif"],
            Directory.EnumerateFileSystemEntries(_mod, "*", SearchOption.AllDirectories)
                .Select(Path.GetFileName));
    }

    private bool IgnoringCase(string path) =>
        Path.GetRelativePath(_mod, path).Split(Path.DirectorySeparatorChar)
            .Aggregate(_mod, (folder, name) => folder.Length == 0 || !Directory.Exists(folder)
                ? ""
                : Directory.EnumerateFileSystemEntries(folder).FirstOrDefault(entry =>
                    string.Equals(Path.GetFileName(entry), name, StringComparison.OrdinalIgnoreCase)) ?? "")
            .Length > 0;
}
