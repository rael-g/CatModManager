using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.Core.Services.GameDiscovery;

public class GameDiscoveryService : IGameDiscoveryService
{
    private const long MinExeSizeBytes = 512 * 1024; // 512 KB

    private static readonly HashSet<string> _excluded = new(StringComparer.OrdinalIgnoreCase)
    {
        "UnityCrashHandler64.exe", "UnityCrashHandler32.exe",
        "UE4PrereqSetup_x64.exe", "UE4PrereqSetup_x86.exe",
        "UE5PrereqSetup_x64.exe",
        "DXSETUP.exe", "dxsetup.exe",
        "vcredist_x64.exe", "vcredist_x86.exe",
        "dotnet.exe", "dotnetfx.exe",
        "crashpad_handler.exe", "CrashReportClient.exe",
        "EpicInstaller.exe", "EasyAntiCheat.exe", "EasyAntiCheat_EOS.exe",
        "BattlEye.exe", "BEService.exe",
        "GameOverlayUI.exe", "steam.exe",
        "installerw.exe", "unins000.exe",
    };

    private static readonly HashSet<string> _notExecutableContent = new(StringComparer.OrdinalIgnoreCase)
    {
        ".so", ".dll", ".dat", ".bin", ".pak", ".debug", ".txt", ".md", ".html", ".htm",
        ".svg", ".png", ".jpg", ".ico", ".json", ".ini", ".cfg", ".xml", ".vdf", ".log",
    };

    private readonly IGameSupportService _gameSupportService;
    private readonly IEnumerable<IGameScanner> _scanners;

    public GameDiscoveryService(IGameSupportService gameSupportService, IEnumerable<IGameScanner> scanners)
    {
        _gameSupportService = gameSupportService;
        _scanners = scanners;
    }

    public Task<IReadOnlyList<GameInstallation>> ScanAsync(CancellationToken ct = default)
        => Task.Run(() => Scan(ct), ct);

    private IReadOnlyList<GameInstallation> Scan(CancellationToken ct)
    {
        var results = new List<GameInstallation>();
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var supports = _gameSupportService.GetAllSupports()
                           .Where(s => s.GameId != "generic")
                           .ToList();

        var bySteamId = supports
            .Where(s => s.SteamAppId > 0)
            .GroupBy(s => s.SteamAppId)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var scanner in _scanners)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var info in scanner.Scan(ct))
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(info.InstallDir) || !Directory.Exists(info.InstallDir)) continue;
                    if (!seenFolders.Add(info.InstallDir)) continue;

                    IGameSupport? knownSupport = null;
                    if (info.StoreName == "Steam" && info.AppId.HasValue)
                        knownSupport = bySteamId.GetValueOrDefault((int)info.AppId.Value);

                    var exe = info.ExePath;
                    if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                        exe = FindExecutable(info.InstallDir, knownSupport, info.Name);

                    // Not finding one narrows what we can offer; it does not remove the game. The
                    // user fills the field, exactly as they do for a game no store knows about.
                    if (!string.IsNullOrEmpty(exe) && !seenExes.Add(exe)) continue;

                    var detected = knownSupport
                        ?? (string.IsNullOrEmpty(exe) ? null : supports.FirstOrDefault(s => s.CanSupport(exe)));

                    results.Add(new GameInstallation(
                        info.Name, exe ?? string.Empty, info.InstallDir, info.StoreName, detected));
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { /* Log error via event bus if needed */ }
        }

        return results.OrderBy(r => r.DisplayName).ToList();
    }

    /// <summary>
    /// A suggestion for the game's launch target, or null when nothing plausible is in the folder.
    /// Null is an ordinary outcome: the caller still lists the game and the user fills the field.
    /// </summary>
    private static string? FindExecutable(string gameFolder, IGameSupport? knownSupport, string gameName)
    {
        if (knownSupport != null)
        {
            var rel = knownSupport.RequiredFiles
                .FirstOrDefault(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (rel != null)
            {
                var full = Path.GetFullPath(Path.Combine(gameFolder, rel));
                if (File.Exists(full)) return full;
            }
        }

        var pool = Candidates(gameFolder)
            .Where(e => !_excluded.Contains(Path.GetFileName(e)))
            .ToList();

        if (pool.Count == 0) return null;
        if (pool.Count == 1) return pool[0];

        // Size only ranks candidates here; it never decides whether one is offered at all.
        var bySize = pool.Where(e => Length(e) >= MinExeSizeBytes).ToList();
        if (bySize.Count > 0) pool = bySize;

        var wanted = Squash(gameName);
        var byName = pool.FirstOrDefault(e =>
            Squash(Path.GetFileNameWithoutExtension(e)).Contains(wanted, StringComparison.OrdinalIgnoreCase));

        return byName ?? pool.OrderByDescending(Length).First();
    }

    /// <summary>
    /// Windows executables first, then the same search one level down for the layouts that nest them
    /// (Unreal's <c>Binaries/Win64</c>), then native binaries for games that ship no <c>.exe</c> at
    /// all.
    /// </summary>
    private static List<string> Candidates(string gameFolder)
    {
        var top = Files(gameFolder, "*.exe");
        if (top.Count > 0) return top;

        var nested = new List<string>();
        foreach (var sub in Directories(gameFolder))
        {
            nested.AddRange(Files(sub, "*.exe"));
            foreach (var deeper in Directories(sub))
                nested.AddRange(Files(deeper, "*.exe"));
        }
        if (nested.Count > 0) return nested;

        return OperatingSystem.IsWindows() ? [] : NativeBinaries(gameFolder);
    }

    /// <summary>Top-level files carrying the execute bit, minus the data that also carries it.</summary>
    private static List<string> NativeBinaries(string gameFolder)
    {
        var found = new List<string>();
        if (OperatingSystem.IsWindows()) return found;

        foreach (var file in Files(gameFolder, "*"))
        {
            if (_notExecutableContent.Contains(Path.GetExtension(file))) continue;
            try
            {
                if ((File.GetUnixFileMode(file) & UnixFileMode.UserExecute) != 0)
                    found.Add(file);
            }
            catch { }
        }
        return found;
    }

    private static List<string> Files(string dir, string pattern)
    {
        try { return Directory.GetFiles(dir, pattern, SearchOption.TopDirectoryOnly).ToList(); }
        catch { return []; }
    }

    private static List<string> Directories(string dir)
    {
        try { return Directory.GetDirectories(dir).ToList(); }
        catch { return []; }
    }

    private static long Length(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }

    /// <summary>Letters and digits only, so "Wasteland 3" can match "Wasteland 3.x86_64".</summary>
    private static string Squash(string text) =>
        new(text.Where(char.IsLetterOrDigit).ToArray());
}
