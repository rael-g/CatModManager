using System;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using CmmPlugin.SaveManager.Services;
using CmmPlugin.SaveManager.Tabs;
using Xunit;

namespace CatModManager.Tests.Plugins.SaveManager;

/// <summary>
/// Deleting a save must not crash the app. Removing the row makes the virtualizing panel recycle
/// its container, clearing a container runs the item template again with nothing in it, and a
/// template that builds a row for that null takes the app down — after the delete has succeeded.
/// </summary>
public class SaveListRowTemplateTests
{
    [AvaloniaFact]
    public void NoItemMeansNoRow()
    {
        var template = SaveManagerTabControl.RowTemplate(
            _ => throw new InvalidOperationException("a row was built for nothing"));

        // What Avalonia does to a container it is recycling.
        var built = template.Build(null);

        Assert.NotNull(built);
    }

    [AvaloniaFact]
    public void AnItemStillGetsItsRow()
    {
        var marker   = new TextBlock { Text = "row" };
        var template = SaveManagerTabControl.RowTemplate(_ => marker);

        var built = template.Build(new SaveSlot { Label = "before launch" });

        Assert.Same(marker, built);
    }
}
