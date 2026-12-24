using System;
using System.Collections.Generic;
using System.Linq;
using CatModManager.Core.Imports;
using CatModManager.Core.Services.Downloads;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <summary>The downloads the imports into a profile still wait for, by name.</summary>
public sealed class WaitingDownloads(
    ImportStore imports, Func<IReadOnlyList<WantedItem>> wanted, Func<IReadOnlyList<DownloadItem>> items)
{
    public IReadOnlyList<string> Of(long profileId)
    {
        var mine = imports.LoadAll().Where(i => i.ProfileId == profileId).Select(i => i.Id).ToHashSet();
        if (mine.Count == 0) return [];

        var waited = wanted().Where(item => item.Wants.Any(want => mine.Contains(want.ImportId)))
            .Select(item => item.Id).ToHashSet();
        return items().Where(item => waited.Contains(item.Id)).Select(item => item.Name).ToList();
    }
}
