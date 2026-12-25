using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using CatModManager.Ui;
using CatModManager.Ui.Views;
using Xunit;

namespace CatModManager.Tests.Ui.Views;

public class SidebarVersionTests
{
    [AvaloniaFact]
    public void TheSidebarNamesTheVersionTheAppWasBuiltWith()
    {
        var built = typeof(App).Assembly.GetName().Version!.ToString(3);

        var texts = new SidebarView().GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text);

        Assert.Contains($"CMM v{built}", texts);
    }
}
