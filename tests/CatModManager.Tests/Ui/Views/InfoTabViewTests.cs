using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.Core.Models;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views.Inspector;
using NSubstitute;
using Xunit;

namespace CatModManager.Tests.Ui.Views;

public class InfoTabViewTests
{
    [AvaloniaFact]
    public void TheActionsOnAModAreOnlyThereWithOne()
    {
        var state = Substitute.For<IModManagerState>();
        state.InspectedMod.Returns((IModInfo?)null);
        var vm = new InfoTabViewModel(
            state, Substitute.For<IModAction>(), Substitute.For<IModAction>(), Substitute.For<IModAction>());
        var view = new InfoTabView { DataContext = vm };
        var window = new Window { Content = view, Width = 380, Height = 800 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain("OPEN FOLDER", Shown(view));
        Assert.DoesNotContain("REMOVE MOD", Shown(view));

        state.InspectedMod.Returns(new Mod("SkyUI", "/mods/SkyUI", 0));
        state.InspectedModChanged += Raise.Event<Action>();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("OPEN FOLDER", Shown(view));
        Assert.Contains("REMOVE MOD", Shown(view));
        window.Close();
    }

    private static string[] Shown(Control view) =>
        view.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text ?? "")
            .ToArray();
}
