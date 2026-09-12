using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using System.Linq;
using Avalonia.Media;
using CatModManager.Capabilities;
using CatModManager.Theme;
using CmmPlugin.BethesdaTools.Models;

namespace CmmPlugin.BethesdaTools.Tabs;

/// <summary>
/// Code-only Avalonia UserControl for the PLUGINS inspector tab.
/// Shows the ESP/ESM/ESL load order with enable/disable and reorder controls.
/// </summary>
public class PluginsTabControl : UserControl
{
    private readonly PluginsTabViewModel _vm;
    private readonly TextBlock _statusText;

    public PluginsTabControl(PluginsTabViewModel vm)
    {
        _vm = vm;

        _statusText = new TextBlock
        {
            Margin = new Thickness(8, 4),
            Foreground = CmmPalette.Brushes.TextSubtle,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap
        };

        // Status also changes on its own (profile switch, mod install), not just on button clicks,
        // so follow the property instead of sampling it once.
        _statusText.Bind(TextBlock.TextProperty,
            new Binding(nameof(PluginsTabViewModel.Status)) { Source = _vm });

        var listBox = BuildListBox();
        var buttonBar = BuildButtonBar(listBox);

        var root = new DockPanel();
        DockPanel.SetDock(_statusText, Dock.Top);
        DockPanel.SetDock(buttonBar, Dock.Bottom);
        root.Children.Add(_statusText);
        root.Children.Add(buttonBar);
        root.Children.Add(listBox);

        Content = root;
    }

    private ListBox BuildListBox()
    {
        var listBox = new ListBox
        {
            ItemsSource = _vm.Entries,
            ItemTemplate = new FuncDataTemplate<EspEntry>((entry, _) =>
            {
                // Same guard as the save list: a container being recycled is cleared first, which
                // runs the template with no item. Refreshing the load order clears this collection,
                // so the crash was one list rebuild away from happening here too.
                if (entry is null) return new Panel();

                var grid = new Grid { Margin = new Thickness(2) };
                grid.ColumnDefinitions.Add(new ColumnDefinition(28, GridUnitType.Pixel));
                grid.ColumnDefinitions.Add(new ColumnDefinition(38, GridUnitType.Pixel));
                grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
                grid.ColumnDefinitions.Add(new ColumnDefinition(42, GridUnitType.Pixel));

                var cb = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
                cb.Bind(CheckBox.IsCheckedProperty,
                    new Binding(nameof(EspEntry.IsEnabled)) { Mode = BindingMode.TwoWay });

                var order = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = CmmPalette.Brushes.TextSubtle,
                    FontSize = 11,
                    Margin = new Thickness(2, 0)
                };
                order.Bind(TextBlock.TextProperty,
                    new Binding(nameof(EspEntry.LoadOrder)) { StringFormat = "{0:000}" });

                var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
                name.Bind(TextBlock.TextProperty, new Binding(nameof(EspEntry.FileName)));

                var type = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = CmmPalette.Brushes.TextSubtle,
                    FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                type.Bind(TextBlock.TextProperty, new Binding(nameof(EspEntry.Extension)));

                Grid.SetColumn(cb, 0);
                Grid.SetColumn(order, 1);
                Grid.SetColumn(name, 2);
                Grid.SetColumn(type, 3);
                grid.Children.Add(cb);
                grid.Children.Add(order);
                grid.Children.Add(name);
                grid.Children.Add(type);

                return grid;
            })
        };

        ListReorder.Attach(listBox, () => new LoadOrderReorderSource(_vm));
        return listBox;
    }

    private Panel BuildButtonBar(ListBox listBox)
    {
        var btnRefresh = CmmControls.Button("↺ Refresh", () => _vm.Refresh());
        var btnSave = CmmControls.Button("💾 Save", () => _vm.Save(), CmmButtonKind.Primary);
        var btnSort = CmmControls.Button("ESM first", () => _vm.SortMastersFirst());
        var btnEnableAll = CmmControls.Button("Enable all", () => _vm.EnableAll());
        var btnDisableAll = CmmControls.Button("Disable all", () => _vm.DisableAll());
        var btnUp = CmmControls.Button("▲", () =>
        {
            if (listBox.SelectedItem is EspEntry e) _vm.MoveUp(e);
        });
        var btnDown = CmmControls.Button("▼", () =>
        {
            if (listBox.SelectedItem is EspEntry e) _vm.MoveDown(e);
        });

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(4)
        };
        bar.Children.Add(btnRefresh);
        bar.Children.Add(btnSave);
        bar.Children.Add(btnSort);
        bar.Children.Add(btnEnableAll);
        bar.Children.Add(btnDisableAll);
        bar.Children.Add(btnUp);
        bar.Children.Add(btnDown);

        // Save/reorder are meaningless until a supported game with a locatable plugins.txt is active.
        // Refresh stays enabled — it's how the user re-checks after fixing the setup.
        foreach (var child in bar.Children.Where(c => c != btnRefresh))
            child.Bind(IsEnabledProperty, new Binding(nameof(PluginsTabViewModel.CanEdit)) { Source = _vm });

        return bar;
    }
}

