using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using CatModManager.Ui.ViewModels;
using Xunit;

namespace CatModManager.Tests.Cycle;

/// <summary>A scan of the mods folder never costs a mod that is still installed, or its recipe.</summary>
[Integration]
public sealed class ModsAtRiskTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "CMM_Risk_" + Guid.NewGuid().ToString("N"));
    private readonly CycleRig _rig;
    private readonly SqliteModRecipeStore _recipes;
    private long _profile;

    public ModsAtRiskTests()
    {
        _rig = new CycleRig(_root);
        _recipes = new SqliteModRecipeStore(new AppDatabase(new TempPathService(_rig.AppData)));
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [AvaloniaFact]
    public async Task ARefreshThatAddsAModKeepsTheRecipesOfTheRest()
    {
        var app = await StartAsync();
        CycleRig.Write(Path.Combine(PathOf("Dropped"), "Dropped.esp"), "dropped");

        await app.RefreshCommand.ExecuteAsync(null);
        await app.ProfileManager.FinishSavesAsync();

        foreach (var name in new[] { "Water", "Stone" })
            Assert.NotNull(await _recipes.LoadAsync(CycleRig.GameId, PathOf(name)));
    }

    private string PathOf(string mod) => Path.Combine(_rig.Mods, mod);

    /// <summary>The application, open on a profile with two mods installed from a package.</summary>
    private async Task<MainWindowViewModel> StartAsync()
    {
        await _rig.CreateGameAsync();
        _profile = Assert.Single(await _rig.Profiles.ListProfilesAsync(CycleRig.GameId)).Id;

        var mods = new[] { "Water", "Stone" }.Select((name, i) => new Mod(name, PathOf(name), 1 - i)).ToList();
        foreach (var mod in mods) CycleRig.Write(Path.Combine(mod.ModRootPath, mod.Name + ".esp"), mod.Name);
        await _rig.Profiles.SaveProfileAsync(
            new Profile { Id = _profile, Name = CycleRig.Profile, GameId = CycleRig.GameId, Mods = mods });
        foreach (var mod in mods)
            await _recipes.SaveAsync(CycleRig.GameId, mod,
                new ModRecipe { Package = new RecipePackage(mod.Name + ".zip") });

        var app = await App.StartAsync(_rig);
        await app.ProfileManager.RefreshListAsync(app.ProfileManager.CurrentProfile?.Id);
        Assert.True(await app.ProfileManager.SwitchToAsync(_profile));
        await app.ProfileManager.FinishSavesAsync();
        return app;
    }
}
