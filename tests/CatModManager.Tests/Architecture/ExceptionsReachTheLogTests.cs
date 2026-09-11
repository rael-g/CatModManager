using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace CatModManager.Tests.Architecture;

/// <summary>
/// A log that has no record of an error is useless at the one moment anybody opens it.
///
/// The shape this guards against is an exception turned into a sentence for the user and then
/// dropped: the status bar shows it until the next action overwrites it, and whoever was not looking
/// at the screen has lost the only account that ever existed — including the stack trace, which is
/// the half that says where it happened.
/// </summary>
public class ExceptionsReachTheLogTests
{
    /// <summary>
    /// Catch blocks whose failure is reported somewhere else on purpose, or which have no logger to
    /// reach. Each entry is a file name and the reason it is not a defect.
    /// </summary>
    private static readonly Dictionary<string, string> Excused = new(StringComparer.Ordinal)
    {
        ["Program.cs"]             = "runs before the log service exists; writes to the IPC log instead",
        ["LogService.cs"]          = "logging must never be the thing that breaks a session",
        ["ConfigService.cs"]       = "no logger; a corrupt config silently becoming defaults is its own defect",
        ["TomlProfileService.cs"]  = "no logger; same defect as ConfigService",
        ["CustomGameSupport.cs"]   = "static factory with no logger; same defect as ConfigService",
        ["HardlinkDriver.cs"]      = "the message is the diagnosis being built for the log itself",
        ["MountSurvey.cs"]         = "takes an Action<string>, and the caller passes the log",
        ["CatVirtualFileSystem.cs"] = "rethrows, so the catch above it logs with the stack intact",
        ["NexusModInspectorTab.cs"] = "no logger, and nothing constructs it — the plugin registers no inspector tab",
    };

    private static readonly Regex UserFacing = new(
        @"(return\s+\w*(Result|InstallResult)\S*\.Failure\(|StatusMessage\s*=|\.Text\s*=|\.Fail\()",
        RegexOptions.Compiled);

    [Fact]
    public void AnExceptionTurnedIntoAMessageForTheUserIsLoggedFirst()
    {
        var offenders = new List<string>();

        foreach (var file in SourceFiles())
        {
            string name = Path.GetFileName(file);
            if (Excused.ContainsKey(name)) continue;

            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("catch (Exception ex)")) continue;

                var body = Body(lines, i);
                if (!body.Any(l => UserFacing.IsMatch(l))) continue;
                if (body.Any(l => l.Contains("LogError"))) continue;

                offenders.Add($"{name}:{i + 1}");
            }
        }

        Assert.True(offenders.Count == 0,
            "These turn an exception into a message and leave no record of it — call LogError(message, ex) " +
            "before returning, or excuse the file with a reason:\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// The lines of the catch block starting at <paramref name="start"/>. Brace counting rather than
    /// a parser: a single-line catch and a braced one both have to be read, and the bodies in this
    /// codebase are short enough that nothing nested confuses the count.
    /// </summary>
    private static List<string> Body(string[] lines, int start)
    {
        var body = new List<string>();
        int depth = 0;
        bool opened = false;

        for (int i = start; i < lines.Length && i < start + 40; i++)
        {
            body.Add(lines[i]);
            foreach (char c in lines[i])
            {
                if (c == '{') { depth++; opened = true; }
                else if (c == '}') depth--;
            }
            if (opened && depth <= 0) break;
        }

        return body;
    }

    private static IEnumerable<string> SourceFiles()
    {
        var root = RepositoryRoot();
        return Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                                 && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
