using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.Core.Services;
using CatModManager.Ui;
using CatModManager.Ui.ViewModels;
using CatModManager.Ui.Views;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CatModManager.Tests.Pictures;

/// <summary>
/// The application started over its own data directory, as at startup, and driven through the visual
/// tree. Only one can be open on the machine at a time.
/// </summary>
internal sealed class ScreenSession : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(120);

    private readonly FileStream _turn;
    private readonly string? _dataHome;
    private readonly string? _winePrefix;
    private ClassicDesktopStyleApplicationLifetime? _lifetime;

    public MainWindow Window { get; private set; } = null!;

    private ScreenSession(FileStream turn)
    {
        _turn = turn;
        _dataHome = Environment.GetEnvironmentVariable(CatPathService.DataHomeVariable);
        _winePrefix = Environment.GetEnvironmentVariable("WINEPREFIX");
    }

    private static App App => (App)Application.Current!;

    public static async Task<ScreenSession> OpenAsync(bool withContent)
    {
        var session = new ScreenSession(await TakeTurnAsync());
        try
        {
            await session.StartAsync(withContent);
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    private async Task StartAsync(bool withContent)
    {
        Delete();
        Directory.CreateDirectory(ScreenFixture.DataHome);
        Environment.SetEnvironmentVariable(CatPathService.DataHomeVariable, ScreenFixture.DataHome);
        Environment.SetEnvironmentVariable("WINEPREFIX", null);

        if (withContent) await ScreenFixture.SeedAsync();

        _lifetime = new ClassicDesktopStyleApplicationLifetime();
        SetLifetime(_lifetime);
        App.OnFrameworkInitializationCompleted();
        await App.Services!.GetRequiredService<MainWindowViewModel>().InitialLoadTask;

        Window = (MainWindow)_lifetime.MainWindow!;
        Window.Width = 1440;
        Window.Height = 900;
        Window.Show();
        Dispatcher.UIThread.RunJobs();

        Find<TextBlock>("VersionText").Text = "CMM v0.0.0";
    }

    public T Find<T>(string name) where T : Control =>
        Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"No {typeof(T).Name} named '{name}' is on screen.");

    public void SelectTab(string control, string header)
    {
        var tabs = Find<TabControl>(control);
        var tab = tabs.Items.OfType<TabItem>().FirstOrDefault(t => t.Header as string == header)
            ?? throw new InvalidOperationException($"No tab '{header}' in {control}.");
        tab.IsSelected = true;
        Dispatcher.UIThread.RunJobs();
    }

    public async Task SelectModAsync(string name)
    {
        await ShowsAsync(Window, name);
        var list = Find<ListBox>("ModsListBox");
        var row = list.GetVisualDescendants().OfType<ListBoxItem>()
            .First(item => Texts(item).Contains(name));
        list.SelectedItem = row.DataContext;
        Dispatcher.UIThread.RunJobs();
    }

    public async Task<Window> OpenDialogAsync(params string[] menuPath)
    {
        ItemsControl menu = Find<Menu>("TopMenu");
        foreach (var header in menuPath)
            menu = menu.GetLogicalChildren().OfType<MenuItem>()
                .First(m => (m.Header as string)?.Replace("_", "") == header);

        menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await UntilAsync(() => Window.OwnedWindows.Count == 1, "the dialog is open");
        return Window.OwnedWindows[0];
    }

    public static IEnumerable<string> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text ?? "");

    public static Task ShowsAsync(Visual root, string text) =>
        UntilAsync(() => Texts(root).Contains(text), $"'{text}' is on screen");

    public static async Task UntilAsync(Func<bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            if (waited.Elapsed > Patience) throw new TimeoutException($"Never happened: {what}.");
            await Task.Delay(10);
        }
    }

    /// <summary>The frame once two in a row come out identical.</summary>
    public static async Task<Bitmap> FrameAsync(Window window)
    {
        byte[]? previous = null;
        Bitmap? frame = null;
        await UntilAsync(() =>
        {
            frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn.");
            using var png = new MemoryStream();
            frame.Save(png);
            var current = png.ToArray();
            bool same = previous != null && current.AsSpan().SequenceEqual(previous);
            previous = current;
            return same;
        }, "the screen stops changing");
        return frame!;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (Window != null)
            {
                bool closed = false;
                Window.Closed += (_, _) => closed = true;
                Window.Close();
                await UntilAsync(() => closed, "the window closes");
                (App.Services as IDisposable)?.Dispose();
            }

            SqliteConnection.ClearAllPools();
            Delete();
        }
        finally
        {
            _lifetime?.Dispose();
            SetLifetime(null);
            Environment.SetEnvironmentVariable(CatPathService.DataHomeVariable, _dataHome);
            Environment.SetEnvironmentVariable("WINEPREFIX", _winePrefix);
            App.OnFrameworkInitializationCompleted();
            _turn.Dispose();
        }
    }

    // The public setter refuses once the application is initialized, and it already is by now.
    private static void SetLifetime(IApplicationLifetime? lifetime) =>
        typeof(Application)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(field => field.FieldType == typeof(IApplicationLifetime))
            .SetValue(App, lifetime);

    private static async Task<FileStream> TakeTurnAsync()
    {
        FileStream? turn = null;
        await UntilAsync(() =>
        {
            try
            {
                turn = new FileStream(ScreenFixture.Root + ".lock", FileMode.OpenOrCreate,
                                      FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (IOException) { return false; }
        }, "no other run is drawing the screens");
        return turn!;
    }

    private static void Delete()
    {
        if (Directory.Exists(ScreenFixture.Root)) Directory.Delete(ScreenFixture.Root, recursive: true);
    }
}
