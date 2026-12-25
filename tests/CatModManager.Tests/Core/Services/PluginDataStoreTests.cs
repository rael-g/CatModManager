using System;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

[Integration]
public sealed class PluginDataStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-plugindata-" + Path.GetRandomFileName());
    private readonly SqlitePluginDataStore _store;
    private readonly SqliteProfileService _profiles;

    public PluginDataStoreTests()
    {
        var database = new AppDatabase(new TempPathService(_root));
        _store = new SqlitePluginDataStore(database, new MockLogService());
        _profiles = new SqliteProfileService(database, _store);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    public sealed class Value
    {
        public string Text { get; set; } = "";
    }

    private Task<long> ProfileAsync(string name) => _profiles.SaveProfileAsync(new Profile { Name = name });

    [Fact]
    public async Task AValueBelongsToOnePluginAndOneProfile()
    {
        long one = await ProfileAsync("One"), two = await ProfileAsync("Two");

        _store.For("a").Set(one, "k", new Value { Text = "first" });
        _store.For("a").Set(one, "k", new Value { Text = "second" });

        Assert.Equal("second", _store.For("a").Get<Value>(one, "k").Text);
        Assert.Equal("", _store.For("a").Get<Value>(two, "k").Text);
        Assert.Equal("", _store.For("b").Get<Value>(one, "k").Text);
    }

    [Fact]
    public async Task ReadingWritesNothingAndAProfileThatDoesNotExistTakesNothing()
    {
        long one = await ProfileAsync("One");

        _store.For("a").Get<Value>(one, "k");
        _store.For("a").Set(one + 100, "k", new Value { Text = "lost" });

        Assert.Empty(_store.AllOf(one));
        Assert.Empty(_store.AllOf(one + 100));
    }

    [Fact]
    public async Task ANewProfileCopiedFromAnotherStartsWithItsData()
    {
        long one = await ProfileAsync("One");
        _store.For("a").Set(one, "k", new Value { Text = "x" });

        long copy = await _profiles.SaveProfileAsync(new Profile { Name = "Copy", CopiedFrom = one });
        _store.For("a").Set(one, "k", new Value { Text = "later" });

        Assert.Equal("x", _store.For("a").Get<Value>(copy, "k").Text);
    }

    [Fact]
    public async Task APluginBringsItsDataUpToDateBeforeACopyOrAListingAndOneThatThrowsStopsNeither()
    {
        long one = await ProfileAsync("One");
        _store.For("broken").Gathering += _ => throw new InvalidOperationException("no");
        var data = _store.For("a");
        int asked = 0;
        data.Gathering += profile => data.Set(profile, "k", new Value { Text = $"{++asked}" });

        long copy = await _profiles.SaveProfileAsync(new Profile { Name = "Copy", CopiedFrom = one });

        Assert.Equal("1", data.Get<Value>(copy, "k").Text);
        Assert.Equal("""{"Text":"2"}""", _store.AllOf(one)["a"]["k"]);
    }

    [Fact]
    public async Task EverythingOfAProfileIsListedByPluginAndGoesWithIt()
    {
        long one = await ProfileAsync("One");
        _store.For("here").Set(one, "k", new Value { Text = "x" });
        _store.For("gone").Set(one, "other", new Value { Text = "y" });

        var all = _store.AllOf(one);

        Assert.Equal("""{"Text":"x"}""", all["here"]["k"]);
        Assert.Equal("""{"Text":"y"}""", all["gone"]["other"]);
        await _profiles.DeleteProfileAsync(one);
        Assert.Empty(_store.AllOf(one));
    }

    [Fact]
    public async Task APluginThatFailedToLoadHasNoDataInARecipe()
    {
        long one = await ProfileAsync("One");
        _store.For("broken").Set(one, "k", new Value { Text = "x" });
        _store.Drop("broken");

        var recipe = _store.ForRecipe(one, []);

        Assert.Empty(recipe.Values);
        Assert.Equal(["broken"], recipe.NotLoaded);
        Assert.Equal("x", _store.For("broken").Get<Value>(one, "k").Text);
    }

    [Fact]
    public async Task ARecipeTakesEachValueAsItsPluginTrimsItAndTheStoredOneStays()
    {
        long one = await ProfileAsync("One");
        var trims = _store.For("trims");
        trims.Set(one, "cut", new Value { Text = "x" });
        trims.Set(one, "dropped", new Value { Text = "y" });
        _store.For("whole").Set(one, "k", new Value { Text = "z" });
        trims.ForRecipes((key, _, enabled) => key == "cut" ? $"\"{Assert.Single(enabled).Name}\"" : null);

        var recipe = _store.ForRecipe(one, [new EnabledMod("Armour", "folder")]);

        Assert.Equal("\"Armour\"", Assert.Single(recipe.Values["trims"]).Value);
        Assert.Equal("""{"Text":"z"}""", recipe.Values["whole"]["k"]);
        Assert.Empty(recipe.Failed);
        Assert.Equal("x", trims.Get<Value>(one, "cut").Text);
        Assert.Equal("y", trims.Get<Value>(one, "dropped").Text);
    }
}
