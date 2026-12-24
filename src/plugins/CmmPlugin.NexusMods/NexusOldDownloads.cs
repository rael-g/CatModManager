using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using Microsoft.Data.Sqlite;

namespace CmmPlugin.NexusMods;

/// <summary>Hands the list the plugin kept in nexus.db to CMM, once. The database is only read.</summary>
internal static class NexusOldDownloads
{
    private const string SettingsKey = "old-download-list";

    internal sealed class Handover
    {
        public bool Done { get; set; }
    }

    public static async Task AdoptOnceAsync(string databasePath, IDownloads downloads, IPluginSettings settings,
        IPluginLogger log)
    {
        if (settings.Get<Handover>(SettingsKey).Done) return;

        try
        {
            var files = Read(databasePath, log);
            if (files.Count > 0) await downloads.Adopt(files);
            settings.Set(SettingsKey, new Handover { Done = true });
        }
        catch (Exception ex)
        {
            log.LogError("[NexusMods] Could not move the old download list to CMM", ex);
        }
    }

    /// <summary>One entry for each file on disk, or one without a file for what never reached it.</summary>
    internal static IReadOnlyList<AdoptedDownload> Read(string databasePath, IPluginLogger log)
    {
        if (!File.Exists(databasePath)) return [];

        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly }.ToString());
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'downloads'";
        if (command.ExecuteScalar() == null) return [];

        command.CommandText = """
            SELECT mod_name, file_name, local_path, mod_id, file_id, game_domain, version, category
            FROM downloads ORDER BY id
            """;

        var rows = new List<AdoptedDownload>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            string name = reader.GetString(0), fileName = reader.GetString(1), path = reader.GetString(2);
            int modId = reader.GetInt32(3), fileId = reader.GetInt32(4);
            string domain = reader.GetString(5);

            var reference = modId > 0 && fileId > 0 && domain.Length > 0 ? NexusReference.Mod(domain, modId, fileId)
                : path.Length > 0 ? NexusReference.Archive(fileName)
                : null;
            if (reference == null)
            {
                log.Log($"[NexusMods] Left out of the download list, it names no file: {name}");
                continue;
            }

            rows.Add(new AdoptedDownload(
                new DownloadRequest(NexusDownloadSource.SourceId, reference)
                {
                    Name = OrNull(name),
                    Version = OrNull(reader.GetString(6)),
                    Group = OrNull(reader.GetString(7))
                },
                OrNull(path)));
        }

        return rows.GroupBy(r => r.Request.Reference)
            .SelectMany(same => same.Where(r => r.FilePath != null).DistinctBy(r => r.FilePath)
                .DefaultIfEmpty(same.First()))
            .ToList();
    }

    private static string? OrNull(string value) => value.Length == 0 ? null : value;
}
