using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Services;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>The downloads the imports into a profile still wait for, by name.</summary>
public sealed class WaitingDownloads(
    AppDatabase database, Func<IReadOnlyList<WantedItem>> wanted, Func<IReadOnlyList<DownloadItem>> items)
{
    public IReadOnlyList<string> Of(long profileId)
    {
        var imports = new HashSet<long>();
        using (var connection = database.Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id FROM imports WHERE profile_id = @p";
            command.Parameters.AddWithValue("@p", profileId);
            using var reader = command.ExecuteReader();
            while (reader.Read()) imports.Add(reader.GetInt64(0));
        }
        if (imports.Count == 0) return [];

        var waited = wanted().Where(item => item.Wants.Any(want => imports.Contains(want.ImportId)))
            .Select(item => item.Id).ToHashSet();
        return items().Where(item => waited.Contains(item.Id)).Select(item => item.Name).ToList();
    }
}
