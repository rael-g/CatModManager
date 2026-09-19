using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

/// <summary>
/// Comparing every mod against every other one is a directory walk over the whole mod folder. It
/// runs when CMM changes who is mounted or in what order, and not once more.
/// </summary>
public class ModConflictIndexTests
{
    private readonly CountingResolver _resolver = new();
    private readonly List<Mod>        _mods     = [new Mod("A", "/a", 0), new Mod("B", "/b", 1)];

    private ModConflictIndex Index() => new(_resolver, () => _mods);

    [Fact]
    public async Task TheReportIsComputedOnceAndKept()
    {
        var index = Index();

        await index.ForAsync(_mods[0]);
        await index.ForAsync(_mods[1]);
        await index.ForAsync(_mods[0]);

        Assert.Equal(1, _resolver.Calls);
    }

    [Fact]
    public async Task InvalidatingMakesTheNextReaderPayForANewOne()
    {
        var index = Index();

        await index.ForAsync(_mods[0]);
        index.Invalidate();
        await index.ForAsync(_mods[0]);

        Assert.Equal(2, _resolver.Calls);
    }

    /// <summary>
    /// Two mods may be called the same thing. Looking a report up by name would hand one of them the
    /// other's conflicts, which is a lie about which files reach the game.
    /// </summary>
    [Fact]
    public async Task TwoModsWithTheSameNameGetTheirOwnReports()
    {
        _mods.Clear();
        _mods.Add(new Mod("Textures", "/one", 0));
        _mods.Add(new Mod("Textures", "/two", 1));

        _resolver.Report = mods => mods.Select(m => new ConflictReport
        {
            Mod       = m,
            Conflicts = [new ModConflictInfo(m.ModRootPath, "Other", ConflictType.Loses)]
        }).ToList();

        var index = Index();

        Assert.Equal("/two", (await index.ForAsync(_mods[1])).Single().FilePath);
    }

    /// <summary>A mod the report does not mention is a mod nothing disputes.</summary>
    [Fact]
    public async Task AModMissingFromTheReportHasNoConflicts()
    {
        Assert.Empty(await Index().ForAsync(new Mod("Elsewhere", "/c", 9)));
    }

    private sealed class CountingResolver : IConflictResolver
    {
        public int Calls { get; private set; }

        public Func<IEnumerable<Mod>, IReadOnlyList<ConflictReport>> Report { get; set; } =
            mods => mods.Select(m => new ConflictReport { Mod = m }).ToList();

        public IReadOnlyList<ConflictReport> GetConflictReport(IEnumerable<Mod> activeMods)
        {
            Calls++;
            return Report(activeMods);
        }

        public IDictionary<string, IFileSource> ResolveConflicts(
            IEnumerable<Mod> activeMods, string? baseFolderPath, string? dataSubFolder = null,
            IReadOnlyCollection<string>? excludedPaths = null, IDictionary<string, Mod>? owners = null)
            => new Dictionary<string, IFileSource>();
    }
}
