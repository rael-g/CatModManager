using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace CatModManager.Tests.Ui.Views;

public class XamlStructureTests
{
    private static XNamespace av = "https://github.com/avaloniaui";

    private static string GetProjectRoot()
    {
        var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CatModManager.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new Exception("Could not find project root");
    }

    private static XDocument LoadMainWindow() =>
        XDocument.Load(Path.Combine(GetProjectRoot(), "src/CatModManager.Ui/Views/MainWindow.axaml"));

    private static XDocument LoadModList() =>
        XDocument.Load(Path.Combine(GetProjectRoot(), "src/CatModManager.Ui/Views/ModListView.axaml"));

    private static XDocument LoadSidebar() =>
        XDocument.Load(Path.Combine(GetProjectRoot(), "src/CatModManager.Ui/Views/SidebarView.axaml"));

    private static XDocument LoadAppAxaml() =>
        XDocument.Load(Path.Combine(GetProjectRoot(), "src/CatModManager.Ui/App.axaml"));

    [Fact]
    public void ModList_HeaderGrid_And_RowTemplateGrid_HaveIdenticalColumnDefinitions()
    {
        var doc = LoadModList();

        var grids = doc.Descendants(av + "Grid")
            .Select(g => g.Attribute("ColumnDefinitions")?.Value)
            .Where(v => v != null)
            .ToList();

        var modListColDef = "44, 32, *, 100, 70";
        var count = grids.Count(v => v == modListColDef);
        Assert.Equal(2, count);
    }

    [Fact]
    public void RequiredControl_ModsListBox_ExistsWithCorrectName()
    {
        var doc = LoadModList();
        
        var listBox = doc.Descendants(av + "ListBox")
            .FirstOrDefault(l => l.Attribute("Name")?.Value == "ModsListBox");
            
        Assert.NotNull(listBox);
    }

    [Fact]
    public void RequiredControl_ProfileSelector_ExistsWithCorrectName()
    {
        var doc = LoadSidebar();
        
        var selector = doc.Descendants(av + "ComboBox")
            .FirstOrDefault(c => c.Attribute("Name")?.Value == "ProfileSelector");
            
        Assert.NotNull(selector);
    }

    /// <summary>
    /// The split the window is built on: configuring a game or a profile lives in the menus, the
    /// sidebar picks what is open and acts on it, and the command bar only touches the mod list.
    /// Regressions here are how the command bar grew to hold search, profile, group, reorder,
    /// add, mount and launch all at once.
    /// </summary>
    [Fact]
    public void TheCommandBarHoldsOnlyTheModListsOwnControls()
    {
        var doc = LoadModList();

        var reorder = doc.Descendants(av + "ToggleButton")
            .FirstOrDefault(t => t.Attribute("Name")?.Value == "ReorderToggle");
        Assert.NotNull(reorder);

        var commandBar = reorder!.Ancestors(av + "Border").First();
        var inside = commandBar.ToString();

        Assert.DoesNotContain("GameManager.", inside);
        Assert.DoesNotContain("ProfileManager.", inside);
        Assert.DoesNotContain("LaunchGameCommand", inside);
        Assert.DoesNotContain("ToggleMountCommand", inside);
    }

    /// <summary>
    /// The menu does everything. Anything else in the window is a shortcut to something already
    /// there — and a shortcut is allowed to come and go, which is exactly why it cannot be the only
    /// way in.
    ///
    /// "Manage decisions" was reachable from the Files tab and from the review dialog, and both are
    /// conditional: the panel needs the overwrite folder to exist, and the dialog needs something to
    /// have appeared. Answering "ignore all" to a review leaves neither, so the rules that answer
    /// wrote became unreachable from the UI at the moment they most needed correcting.
    /// </summary>
    [Fact]
    public void EveryCommandBehindAConditionalPanelIsAlsoInTheMenu()
    {
        var doc  = LoadMainWindow();
        var menu = doc.Descendants(av + "Menu").Single();

        var inTheMenu = menu.Descendants().Attributes()
            .Select(a => a.Value)
            .Where(v => v.Contains("Command"))
            .ToList();

        var hidden = doc.Descendants()
            .Where(e => e.Attribute("IsVisible")?.Value.Contains("{Binding") == true)
            .SelectMany(e => e.DescendantsAndSelf().Attributes("Command"))
            .Select(a => CommandName(a.Value))
            .Where(n => n != null)
            .Distinct()
            .ToList();

        var unreachable = hidden
            .Where(name => !inTheMenu.Any(m => m.Contains(name!)))
            .Where(name => !ActsOnWhateverIsSelected.Contains(name!))
            .Where(name => name != OpensAContributedFolder)
            .ToList();

        Assert.True(unreachable.Count == 0,
            "Only reachable while something else is on screen: " + string.Join(", ", unreachable));
    }

    /// <summary>
    /// Commands whose subject is the thing on screen: a selected file, a selected tool, an install
    /// that is running. A menu entry for one of these would be greyed out whenever the thing it acts
    /// on is not there, which is the same reachability with worse manners.
    ///
    /// A command with no subject does not belong here. "Open the log folder" needs nothing selected,
    /// and it sat behind a panel until this test said so.
    /// </summary>
    /// <summary>
    /// Opens a path the control beside it already carries. The folders themselves are in the menu —
    /// as the contributed <c>FolderTargets</c> list, which names no command for this test to find.
    /// </summary>
    private const string OpensAContributedFolder = "OpenPathCommand";

    private static readonly string[] ActsOnWhateverIsSelected =
    [
        "CancelInstallCommand",
        "ClearFocusCommand",
        "PromoteToModCommand",
        "SendBackToGameFolderCommand",
        "RemoveToolCommand",
        "SetSelectionEnabledCommand",
        "SetMainGroupOnSelectionCommand",
        "JoinGroupOnSelectionCommand",
        "LeaveGroupOnSelectionCommand",
    ];

    /// <summary>The command's own name, dropping whatever view model path leads to it.</summary>
    private static string? CommandName(string binding)
    {
        var start = binding.IndexOf("{Binding", StringComparison.Ordinal);
        if (start < 0) return null;

        var body = binding[(start + "{Binding".Length)..].Trim(' ', '}');
        if (body.Length == 0 || body.Contains(' ')) return null;

        var dot = body.LastIndexOf('.');
        return dot < 0 ? body : body[(dot + 1)..];
    }

    [Fact]
    public void ProfileSelector_HasCorrectBindings()
    {
        var doc = LoadSidebar();
        
        var selector = doc.Descendants(av + "ComboBox")
            .FirstOrDefault(c => c.Attribute("Name")?.Value == "ProfileSelector");
            
        Assert.NotNull(selector);
        Assert.Contains("AvailableProfiles", selector.Attribute("ItemsSource")?.Value);
        Assert.Contains("CurrentProfile", selector.Attribute("SelectedItem")?.Value);
    }

    [Fact]
    public void ImportantInputs_HaveEnterKeyBinding()
    {
        var doc = LoadModList();
        
        bool HasEnterBinding(XElement textBox)
        {
            var keyBindings = textBox.Descendants(av + "KeyBinding");
            return keyBindings.Any(kb => kb.Attribute("Gesture")?.Value == "Enter");
        }

        var searchTextBox = doc.Descendants(av + "TextBox")
            .FirstOrDefault(t => t.Attribute("PlaceholderText")?.Value == "Search mods...");
        Assert.NotNull(searchTextBox);
        Assert.True(HasEnterBinding(searchTextBox), "Search TextBox should have Enter key binding.");

    }

    [Fact]
    public void AppAxaml_HasRequiredResources()
    {
        var doc = LoadAppAxaml();
        var x = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        
        var brushes = doc.Descendants(av + "SolidColorBrush")
            .Select(b => b.Attribute(x + "Key")?.Value)
            .ToList();
            
        Assert.Contains("AccentColor", brushes);
        Assert.Contains("StatusActive", brushes);
        Assert.Contains("StatusDanger", brushes);
    }

    [Fact]
    public void StatusBar_HasRequiredBindings()
    {
        var doc = LoadMainWindow();
        
        var statusBar = doc.Descendants(av + "Border")
            .FirstOrDefault(b =>
                b.Descendants(av + "TextBlock").Any(tb => tb.Attribute("Text")?.Value.Contains("StatusMessage") == true) &&
                b.Descendants().Attributes().Any(a => a.Value.Contains("MountButtonColor")));
            
        Assert.NotNull(statusBar);
        
        var bindings = statusBar.Descendants()
            .Attributes()
            .Select(a => a.Value)
            .Where(v => v.Contains("{Binding"))
            .ToList();
            
        Assert.Contains(bindings, b => b.Contains("MountButtonColor"));
        Assert.Contains(bindings, b => b.Contains("StatusMessage"));
        Assert.Contains(bindings, b => b.Contains("MountStatusText"));
        Assert.Contains(bindings, b => b.Contains("MountStatusColor"));
    }
}
