using Avalonia;
using Avalonia.Threading;
using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.Ui.Services;

namespace CatModManager.Ui;

sealed class Program
{
    private const string PipeName = "CatModManager_IPC_v1";

    /// <summary>Long enough to reach a running instance, short enough that having none is not a wait.</summary>
    private const int ForwardTimeoutMs = 400;
    private static readonly string LockPath = Path.Combine(Path.GetTempPath(), "CatModManager_IPC_v1.lock");
    private static FileStream? _instanceLock;

    /// <summary>Fired on the UI thread when a link arrives from a second instance.</summary>
    public static event Action<string>? LinkReceived;

    private static string? _pendingLink;

    /// <summary>Set by <c>--no-plugins</c>.</summary>
    public static bool NoPlugins { get; private set; }

    /// <summary>Another instance holds the lock, so it may be using the files of the plugins.</summary>
    public static bool AnotherIsRunning { get; private set; }

    /// <summary>Consumes the link captured at startup (returns it once, then null).</summary>
    public static string? ConsumePendingLink()
    {
        var v = _pendingLink;
        _pendingLink = null;
        return v;
    }

    [STAThread]
    public static void Main(string[] args)
    {
        // Older registrations wrote Exec=… "%u", which hands us the URL wrapped in literal
        // quotes. Strip them so an app installed before that was fixed still works without
        // the user having to re-register the handler.
        string? link = args
            .Select(a => a.Trim('"', '\''))
            .FirstOrDefault(LinkText.IsLink);
        string shown = link == null ? "none" : LinkText.Redacted(link);
        NoPlugins = args.Contains("--no-plugins");
        App.ChecksPluginsAtStart = true;

        // Retried with backoff because an existing instance launched moments ago
        // may not have its IPC pipe listening yet (e.g. two clicks on links in a row).
        if (!string.IsNullOrEmpty(link))
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (TrySendToExistingInstance(link))
                    return;
                if (attempt < 5) Thread.Sleep(300);
            }
        }

        _pendingLink = link;

        // NamedPipeServerStream on Linux silently unlinks and rebinds an existing
        // socket file at the same path instead of failing to bind, so without this
        // gate a second instance can steal the first one's pipe out from under it,
        // leaving the original instance unreachable for the rest of its lifetime.
        if (TryAcquireInstanceLock())
        {
            IpcLog($"acquired instance lock; serving IPC (link={shown})");
            StartPipeServer();
        }
        else
        {
            AnotherIsRunning = true;
            IpcLog($"lock held by another instance; watching for takeover (link={shown})");
            WatchForInstanceLock();
        }

        var logger = new LogService();
        var paths  = new CatPathService();
        var db     = new AppDatabase(paths);

        RecordCrashes(logger);

        GitHubUpdateChecker.CheckInBackground("rael-g", "CatModManager", logger);

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            logger.LogError("Fatal startup error", ex);
        }
    }

    /// <summary>
    /// Writes to the log the failures that kill the process without passing through any catch.
    ///
    /// The try around the message loop below only sees what unwinds out of it, and an exception
    /// thrown after an await never does: it is raised on the thread pool, ends the process, and the
    /// last thing in cmm.log is whatever happened to be logged before it. The user sees the window
    /// vanish and there is nothing to read afterwards.
    /// </summary>
    private static void RecordCrashes(ILogService logger)
    {
        CatModManager.Theme.CmmHandler.Report += (handler, ex) =>
            logger.LogError($"'{handler}' failed", ex);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            logger.LogError("Unhandled exception", e.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, e) =>
            logger.LogError("Faulted task nobody awaited", e.Exception);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();


    private static bool TryAcquireInstanceLock()
    {
        try
        {
            _instanceLock = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Keeps trying to become the IPC server for as long as someone else holds the lock.
    ///
    /// Without this, ownership was decided once at startup and never revisited: when the holder
    /// exited, every other running instance stayed silent forever, so each link click found
    /// nobody listening and opened yet another window. That is easy to hit with two CMMs around
    /// (a host one and one inside distrobox, which share /tmp and therefore share this lock).
    /// </summary>
    private static void WatchForInstanceLock()
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                Thread.Sleep(2000);
                if (!TryAcquireInstanceLock()) continue;
                StartPipeServer();
                return;
            }
        })
        {
            IsBackground = true,
            Name = "CMM IPC Takeover"
        };
        thread.Start();
    }

    /// <summary>
    /// Startup diagnostics for the link hand-off, written before DI (and therefore ILogService)
    /// exists. Goes to a file because a process launched by xdg-open has nowhere to print: its
    /// stdout is the desktop session's, which nobody reads. Anything swallowed here leaves a
    /// hand-off failure with no trace at all.
    /// </summary>
    private static readonly string IpcLogPath =
        Path.Combine(Path.GetTempPath(), "cmm-ipc.log");

    private static void IpcLog(string message)
    {
        try
        {
            File.AppendAllText(IpcLogPath,
                $"{DateTime.Now:HH:mm:ss} [{Environment.ProcessId}] {message}\n");
        }
        catch { /* diagnostics must never break startup */ }
    }

    private static bool TrySendToExistingInstance(string message)
    {
        if (string.IsNullOrEmpty(message)) return false;
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(ForwardTimeoutMs);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(message);
            IpcLog($"forwarded to existing instance: {LinkText.Redacted(message)}");
            return true;
        }
        catch (Exception ex)
        {
            IpcLog($"forward failed ({ex.GetType().Name}: {ex.Message}); " +
                   $"tmp={Path.GetTempPath()} socket={File.Exists(Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + PipeName))}");
            return false;
        }
    }

    private static void StartPipeServer()
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

                    server.WaitForConnection();
                    using var reader = new StreamReader(server);
                    string? msg = reader.ReadLine();

                    if (msg != null && LinkText.IsLink(msg))
                    {
                        string captured = msg;
                        Dispatcher.UIThread.InvokeAsync(() => LinkReceived?.Invoke(captured));
                    }
                }
                catch { /* pipe broken / app exiting — restart loop */ }
            }
        })
        {
            IsBackground = true,
            Name = "CMM IPC Server"
        };
        thread.Start();
    }
}
