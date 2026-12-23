using Avalonia;
using Avalonia.Headless;
using CatModManager.Ui;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(CatModManager.Tests.Support.TestAppBuilder))]

// Avalonia's headless session is one dispatcher shared by the whole assembly, and seven test
// classes now use [AvaloniaFact]. xUnit runs separate collections in parallel by default, so two of
// them could enter Dispatcher.PushFrame at once — which fails with
// "PlatformNotSupportedException: Operation is not supported on this platform", on whichever
// AvaloniaFact happened to be running. That produced an intermittent failure that moved between
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CatModManager.Tests.Support;

public class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
}
