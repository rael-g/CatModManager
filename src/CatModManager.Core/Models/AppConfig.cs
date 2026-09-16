using System.Collections.Generic;

namespace CatModManager.Core.Models;

public class AppConfig
{
    /// <summary>
    /// What to reopen on the next start. Zero means nothing has been opened yet — after which
    /// <see cref="LastProfileName"/> gets one last look, for an installation upgrading from the days
    /// when the name was all there was.
    /// </summary>
    public long LastGameId { get; set; }

    public long LastProfileId { get; set; }

    /// <summary>Read once when there is no id yet, and rewritten from then on. Kept for that.</summary>
    public string LastProfileName { get; set; } = string.Empty;

    public string Theme { get; set; } = "Dark";

    /// <summary>
    /// How the mod list was last ordered, so the choice survives closing the app.
    ///
    /// The column is a string because the values belong to the UI, and an unknown one falls back to
    /// the default rather than failing to start.
    /// </summary>
    public string ModSortColumn { get; set; } = "Priority";

    /// <summary>
    /// Ascending puts the lowest priority on top, which is the load order as MO2 and Vortex show it.
    /// Direction is presentation only: the mount reads the priority, never the order of the rows.
    /// </summary>
    public bool ModSortAscending { get; set; } = true;

    /// <summary>
    /// Folders the user pointed at, searched in addition to the locations the stores are known to
    /// use. One holding a <c>steamapps</c> folder is read as a Steam library; any other is read as a
    /// folder whose subfolders are games.
    /// </summary>
    public List<string> GameSearchFolders { get; set; } = new();
}
