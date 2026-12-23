using System;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CatModManager.PluginSdk;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views;

/// <summary>
/// The left panel: the registered sections one under the other, and the registered buttons at the
/// foot. It takes the window's own view model as its data context.
/// </summary>
public partial class SidebarView : UserControl
{
    public SidebarView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => { if (DataContext is MainWindowViewModel vm) ShowSections(vm); };
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    /// <summary>A section that fails to build is dropped with a line in the log, and takes no other with it.</summary>
    private void ShowSections(MainWindowViewModel vm)
    {
        if (this.FindControl<StackPanel>("Sections") is not { } into) return;
        into.Children.Clear();

        foreach (var section in vm.SidebarSections)
        {
            if (Build(vm, section) is not { } view) continue;

            into.Children.Add(new TextBlock { Text = section.Title, Classes = { "sidebar-section-header" } });
            into.Children.Add(view);
        }
    }

    private static Control? Build(MainWindowViewModel vm, ISidebarSection section)
    {
        try { return section.CreateView() as Control; }
        catch (Exception ex)
        {
            vm.LogError($"Sidebar section '{section.SectionId}' failed", ex);
            return null;
        }
    }
}
