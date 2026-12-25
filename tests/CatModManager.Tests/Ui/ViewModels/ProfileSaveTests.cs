using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;
using CatModManager.Ui.ViewModels;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.ViewModels;

public class ProfileSaveTests
{
    [Fact]
    public async Task AChangeMadeWhileASaveIsEndingIsSaved()
    {
        var mod = new Mod { Name = "Alpha", ModRootPath = "/mods/Alpha", IsEnabled = false };
        var saved = new List<bool>();
        var profiles = Substitute.For<IProfileService>();
        profiles.LoadProfileAsync(1).Returns(new Profile { Id = 1, Name = "Default", Mods = [mod] });
        profiles.ListAllProfilesAsync().Returns([new ProfileSummary(1, "Default")]);
        profiles.SaveProfileAsync(Arg.Any<Profile>()).Returns(async call =>
        {
            await Task.Yield();
            saved.Add(call.Arg<Profile>().Mods[0].IsEnabled);
            return 1L;
        });
        var config = Substitute.For<IConfigService>();
        config.Current.Returns(new AppConfig());
        var vm = new ProfileManagerViewModel(profiles, config, Substitute.For<ILogService>())
        {
            BuildSaveData = () => new Profile { Mods = [mod] },
        };
        await vm.LoadProfileAsync(1);
        config.When(c => c.Save()).Do(_ =>
        {
            if (mod.IsEnabled) return;
            mod.IsEnabled = true;
            vm.AutoSave();
        });

        vm.AutoSave();
        await vm.FinishSavesAsync();

        Assert.Equal([false, true], saved);
    }
}
