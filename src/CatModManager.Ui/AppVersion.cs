using System;

namespace CatModManager.Ui;

public static class AppVersion
{
    public static Version Current { get; } = typeof(AppVersion).Assembly.GetName().Version ?? new Version(0, 0, 0);

    /// <summary>As the window shows it.</summary>
    public static string Label { get; } = $"CMM v{Current.ToString(3)}";
}
