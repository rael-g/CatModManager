using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;

namespace CatModManager.Tests.Support;

public sealed class FakeModOrigins : IModOrigins
{
    private readonly List<InstalledOrigin> _installed = [];

    public List<AdoptedOrigin> Adopted { get; } = [];

    public void Add(string folder, ModOrigin origin, long gameId = 1, string? package = null) =>
        _installed.Add(new InstalledOrigin(gameId, folder, origin, package));

    public IReadOnlyList<InstalledOrigin> From(string source) =>
        _installed.Where(i => i.Origin.Source == source).ToList();

    public Task Adopt(IReadOnlyList<AdoptedOrigin> origins)
    {
        Adopted.AddRange(origins);
        return Task.CompletedTask;
    }
}
