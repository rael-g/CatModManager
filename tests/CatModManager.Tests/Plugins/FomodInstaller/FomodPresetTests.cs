using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.PluginSdk;
using CmmPlugin.FomodInstaller.Models;
using CmmPlugin.FomodInstaller.Wizard;
using Xunit;

namespace CatModManager.Tests.Plugins.FomodInstaller;

public class FomodPresetTests
{
    private static FomodInstallStep Step(string name, string group, params string[] options) => new()
    {
        Name = name,
        Groups = { new FomodGroup
        {
            Name = group,
            Type = GroupType.SelectExactlyOne,
            Plugins = options.Select(o => new FomodPlugin { Name = o }).ToList()
        } }
    };

    private static FomodModuleConfig TwoStepsWithGroupsOfTheSameName() => new()
    {
        InstallSteps = { Step("", "Textures", "2K", "4K"), Step("", "Textures", "2K", "4K") }
    };

    private static FomodPresetStep Chosen(string step, string group, int index, string option) => new()
    {
        Name = step,
        Groups = [new() { Name = group, Options = [new(index, option)] }]
    };

    private static IEnumerable<string> Selected(FomodWizardViewModel vm, FomodModuleConfig config) =>
        config.InstallSteps.Select(s => vm.GetSelection(s, s.Groups[0]).Single());

    [Fact]
    public void GroupsOfTheSameNameAreToldApartByPosition()
    {
        var config = TwoStepsWithGroupsOfTheSameName();
        var vm = new FomodWizardViewModel(config);

        var matched = vm.ApplyPreset(new FomodPreset
        {
            Steps = [Chosen("", "Textures", 1, "4K"), Chosen("", "textures", 0, "2K")]
        });

        Assert.True(matched);
        Assert.Equal(["4K", "2K"], Selected(vm, config));
    }

    private static FomodModuleConfig ThreeSteps() => new()
    {
        InstallSteps =
        {
            Step("Body", "Shape", "Slim", "Curvy"),
            Step("Hair", "Colour", "Red", "Black"),
            Step("Eyes", "Colour", "Blue", "Green"),
        }
    };

    [Fact]
    public void AStepLeftOutOfThePresetDoesNotShiftTheOthers()
    {
        var config = ThreeSteps();
        var vm = new FomodWizardViewModel(config);

        var matched = vm.ApplyPreset(new FomodPreset
        {
            Steps = [Chosen("Body", "Shape", 1, "Curvy"), Chosen("Eyes", "Colour", 1, "Green")]
        });

        Assert.True(matched);
        Assert.Equal(["Curvy", "Red", "Green"], Selected(vm, config));
    }

    [Fact]
    public void StepsInAnotherOrderAndOptionsMovedAreFoundByName()
    {
        var config = ThreeSteps();
        var vm = new FomodWizardViewModel(config);

        var matched = vm.ApplyPreset(new FomodPreset
        {
            Steps =
            [
                Chosen("Eyes", "colour", 0, "Green"),
                Chosen("Hair", "Colour", 1, "Black"),
                Chosen("Body", "Shape", 7, "Curvy"),
            ]
        });

        Assert.True(matched);
        Assert.Equal(["Curvy", "Black", "Green"], Selected(vm, config));
    }

    [Fact]
    public void AnAmbiguousNameIsNotGuessed()
    {
        var config = TwoStepsWithGroupsOfTheSameName();
        config.InstallSteps.Insert(0, Step("Intro", "Welcome", "Ok"));
        var vm = new FomodWizardViewModel(config);

        var matched = vm.ApplyPreset(new FomodPreset { Steps = [Chosen("", "Textures", 1, "4K")] });

        Assert.False(matched);
        Assert.Equal(["Ok", "2K", "2K"], Selected(vm, config));
    }

    [Theory]
    [InlineData("Other step", "Textures", 1, "4K")]
    [InlineData("", "Meshes", 1, "4K")]
    [InlineData("", "Textures", 1, "8K")]
    public void WhatWasFoundStaysSelectedWhenTheRestIsNot(string step, string group, int index, string option)
    {
        var config = TwoStepsWithGroupsOfTheSameName();
        var vm = new FomodWizardViewModel(config);

        var matched = vm.ApplyPreset(new FomodPreset
        {
            Steps = [Chosen("", "Textures", 1, "4K"), Chosen(step, group, index, option)]
        });

        Assert.False(matched);
        Assert.Equal(["4K", "2K"], Selected(vm, config));
    }

    [Theory]
    [InlineData(GroupType.SelectAny, true)]
    [InlineData(GroupType.SelectAtMostOne, true)]
    [InlineData(GroupType.SelectExactlyOne, false)]
    [InlineData(GroupType.SelectAtLeastOne, false)]
    public void AGroupWithNothingChosenStaysEmptyOnlyWhereThatIsAllowed(GroupType type, bool allowed)
    {
        var config = new FomodModuleConfig { InstallSteps = { Step("Body", "Shape", "Slim", "Curvy") } };
        config.InstallSteps[0].Groups[0].Type = type;
        config.InstallSteps[0].Groups[0].Plugins[0].IsDefault = true;
        var vm = new FomodWizardViewModel(config);

        var matched = vm.ApplyPreset(new FomodPreset
        {
            Steps = [new() { Name = "Body", Groups = [new() { Name = "Shape" }] }]
        });

        Assert.Equal(allowed, matched);
        Assert.Equal(allowed ? 0 : 1, vm.GetSelection(config.InstallSteps[0], config.InstallSteps[0].Groups[0]).Count);
    }

    [Fact]
    public void APresetForAnotherInstallerDoesNotMatch()
    {
        var vm = new FomodWizardViewModel(new FomodModuleConfig());

        Assert.False(vm.ApplyPreset(new FomodPreset { Steps = [Chosen("", "Textures", 0, "2K")] }));
    }

    [Fact]
    public void WhatIsChosenIsReadBackByAnotherWizard()
    {
        var config = ThreeSteps();
        var first = new FomodWizardViewModel(config);
        first.TogglePlugin(config.InstallSteps[0], config.InstallSteps[0].Groups[0], config.InstallSteps[0].Groups[0].Plugins[1]);
        first.TogglePlugin(config.InstallSteps[2], config.InstallSteps[2].Groups[0], config.InstallSteps[2].Groups[0].Plugins[1]);

        var second = new FomodWizardViewModel(config);

        Assert.True(second.ApplyPreset(FomodPreset.Parse(first.Chosen().ToChoices().Data)!));
        Assert.Equal(["Curvy", "Red", "Green"], Selected(second, config));
    }
}
