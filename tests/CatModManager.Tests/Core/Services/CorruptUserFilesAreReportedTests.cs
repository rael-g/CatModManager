using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>
/// A file the user owns that cannot be read is answered with a default, so the app still starts.
/// The default is the recovery, not the report: without a line in the log the session looks like the
/// CMM forgetting the settings on its own, and there is nothing to read afterwards that says why.
/// </summary>
[Integration]
public class CorruptUserFilesAreReportedTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "CMM_Corrupt_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static (MockLogService Log, List<string> Lines) Listening()
    {
        var log   = new MockLogService();
        var lines = new List<string>();
        log.OnLog += e => lines.Add(e.Text);
        return (log, lines);
    }

    [Fact]
    public void AConfigThatCannotBeReadIsLoggedBeforeTheDefaultsAreUsed()
    {
        var db = new AppDatabase(new MockCatPathService(TempDir()));
        using (var conn = db.Open())
        {
            using var drop = conn.CreateCommand();
            drop.CommandText = "DROP TABLE app_config";
            drop.ExecuteNonQuery();
        }

        var (log, lines) = Listening();
        var config = new ConfigService(db, log);

        Assert.Equal("Dark", config.Current.Theme);
        Assert.Contains(lines, m => m.Contains("ERROR") && m.Contains("Config"));
    }

    [Fact]
    public async Task AProfileThatCannotBeParsedIsLoggedBeforeTheEmptyOneIsReturned()
    {
        var file = Path.Combine(TempDir(), "broken.toml");
        File.WriteAllText(file, "Name = \"broken\"\n[[Mods]\nthis = ");

        var (log, lines) = Listening();
        var profile = await new TomlProfileService(new PhysicalFileService(), log).LoadProfileAsync(file);

        Assert.Equal("broken", profile!.Name);
        Assert.Contains(lines, m => m.Contains("ERROR") && m.Contains("broken.toml"));
    }

    /// <summary>
    /// The definition throws rather than returning null, so the caller — which is the one holding
    /// the log — decides what to say. A missing file is still not an error.
    /// </summary>
    [Fact]
    public void AGameDefinitionThatCannotBeParsedThrowsInsteadOfVanishing()
    {
        var dir  = TempDir();
        var file = Path.Combine(dir, "game_definition.toml");
        File.WriteAllText(file, "GameId = \"x\"\n[[Broken\n");

        Assert.ThrowsAny<Exception>(() => CustomGameSupport.LoadFromFile(file));
        Assert.Null(CustomGameSupport.LoadFromFile(Path.Combine(dir, "absent.toml")));
    }
}
