using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.Ui.Views;
using Xunit;

namespace CatModManager.Tests.Ui.Views;

public class ModListSelectionTests
{
    [AvaloniaFact]
    public void SelectingARowMovesNothingInIt()
    {
        var theme = new ModListView().FindControl<ListBox>("ModsListBox")!.ItemContainerTheme;
        var list = new ListBox { ItemContainerTheme = theme, ItemsSource = new[] { "SkyUI" } };
        var window = new Window { Content = list, Width = 400, Height = 200 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var unselected = ContentBounds(list);

        list.SelectedIndex = 0;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(unselected, ContentBounds(list));
        window.Close();
    }

    private static Rect ContentBounds(ListBox list)
    {
        var row = list.GetVisualDescendants().OfType<ListBoxItem>().Single();
        var content = row.GetVisualDescendants().OfType<ContentPresenter>().First();
        var text = content.GetVisualDescendants().OfType<TextBlock>().Single();
        return new Rect(text.TranslatePoint(default, row)!.Value, text.Bounds.Size);
    }
}
