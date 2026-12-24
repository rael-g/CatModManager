using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using CatModManager.PluginSdk;
using Microsoft.Data.Sqlite;

namespace CmmPlugin.NexusMods;

/// <summary>Hands the origins the plugin kept in nexus.db to CMM, once. The database is only read.</summary>
internal static class NexusOldTracks
{
    private const string SettingsKey = "old-tracks";

    internal sealed class Handover
    {
        public bool Done { get; set; }
    }

    public static async Task AdoptOnceAsync(string databasePath, IModOrigins origins, IPluginSettings settings,
        IPluginLogger log)
    {
        if (settings.Get<Handover>(SettingsKey).Done) return;

        try
        {
            var tracks = Read(databasePath);
            if (tracks.Count > 0) await origins.Adopt(tracks);
            settings.Set(SettingsKey, new Handover { Done = true });
        }
        catch (Exception ex)
        {
            log.LogError("[NexusMods] Could not move the origins of installed mods to CMM", ex);
        }
    }

    internal static IReadOnlyList<AdoptedOrigin> Read(string databasePath)
    {
        if (!File.Exists(databasePath)) return [];

        using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly }.ToString());
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'tracks'";
        if (command.ExecuteScalar() == null) return [];

        command.CommandText = "SELECT mod_folder_path, mod_id, file_id, game_domain, source_archive_path FROM tracks";

        var tracks = new List<AdoptedOrigin>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            int modId = reader.GetInt32(1), fileId = reader.GetInt32(2);
            var domain = reader.GetString(3);
            if (modId <= 0 || fileId <= 0 || domain.Length == 0) continue;

            tracks.Add(new AdoptedOrigin(reader.GetString(0),
                new ModOrigin(NexusDownloadSource.SourceId, NexusReference.Mod(domain, modId, fileId)),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }

        return tracks;
    }
}
