using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using Xunit;
using Microsoft.Extensions.DependencyInjection;
using CatModManager.Ui;
using Avalonia;

namespace CatModManager.Tests.Core.Services;

public class ProfileSelectorTests
{
    [AvaloniaFact]
    public void UI_ShouldHaveProfileSelector_InMainLayout()
    {
        var window = new MainWindow();
        var app = (App)Application.Current!;
        var vm = app.Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        // Check for ComboBox named ProfileSelector
        var selector = window.FindControl<ComboBox>("ProfileSelector");
        Assert.NotNull(selector);
        
        // Check bindings
        Assert.NotNull(selector.ItemsSource);
        // ItemsSource should be bound to AvailableProfiles
    }

    [AvaloniaFact]
    public async Task ChangingProfile_InUI_ShouldUpdateViewModel()
    {
        var window = new MainWindow();
        var app = (App)Application.Current!;
        var vm = app.Services!.GetRequiredService<MainWindowViewModel>();
        window.DataContext = vm;
        window.Show();

        var selector = window.FindControl<ComboBox>("ProfileSelector");
        Assert.NotNull(selector);

        // Refresh available profiles
        vm.ProfileManager.AvailableProfiles.Clear();
        vm.ProfileManager.AvailableProfiles.Add(new CatModManager.Core.Services.ProfileSummary(1, "Modded"));

        // Simulate UI selection
        selector.SelectedIndex = 0; // "Modded"
        
        // Wait for async LoadProfile
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Modded", vm.ProfileManager.CurrentProfileName);
    }
}
