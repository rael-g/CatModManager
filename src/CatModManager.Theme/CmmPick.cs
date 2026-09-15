using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace CatModManager.Theme;

/// <summary>
/// Asking for a file or a folder, and getting back a path rather than a storage item.
///
/// Every picker gets a place to start from: the candidate paths are tried in order and the first one
/// that exists on disk wins. Without it the dialog opens wherever the desktop last left it, which
/// for "select the mods folder" is almost never near the mods folder.
/// </summary>
public static class CmmPick
{
    public static FilePickerFileType Executables { get; } =
        new("Executables") { Patterns = new[] { "*.exe" } };

    public static FilePickerFileType AnyFile { get; } =
        new("All Files") { Patterns = new[] { "*.*" } };

    /// <summary>A filter of your own: <c>Kind("Mod Archives", "*.zip", "*.7z")</c>.</summary>
    public static FilePickerFileType Kind(string name, params string[] patterns) =>
        new(name) { Patterns = patterns };

    /// <param name="startIn">
    /// Where to open, best candidate first. Paths that do not exist are skipped, so a setting that
    /// was never filled in can be passed as-is.
    /// </param>
    /// <returns>The chosen path, or null when the dialog was dismissed.</returns>
    public static async Task<string?> FolderAsync(Visual owner, string title, params string?[] startIn)
    {
        if (TopLevel.GetTopLevel(owner)?.StorageProvider is not { } storage) return null;

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title                  = title,
            AllowMultiple          = false,
            SuggestedStartLocation = await StartAsync(storage, startIn)
        });

        return PathOf(folders);
    }

    /// <inheritdoc cref="FolderAsync"/>
    /// <param name="types">
    /// The filters offered, first one selected. None means every file, without the dropdown.
    /// </param>
    public static async Task<string?> FileAsync(Visual owner, string title,
                                                IEnumerable<FilePickerFileType>? types = null,
                                                params string?[] startIn)
        => PathOf(await FilesAsync(owner, title, types, false, startIn));

    /// <inheritdoc cref="FileAsync"/>
    /// <returns>The chosen paths, empty when the dialog was dismissed.</returns>
    public static async Task<IReadOnlyList<string>> FilesAsync(Visual owner, string title,
                                                               IEnumerable<FilePickerFileType>? types = null,
                                                               bool allowMultiple = true,
                                                               params string?[] startIn)
    {
        if (TopLevel.GetTopLevel(owner)?.StorageProvider is not { } storage) return [];

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title                  = title,
            AllowMultiple          = allowMultiple,
            SuggestedStartLocation = await StartAsync(storage, startIn),
            FileTypeFilter         = types?.ToArray()
        });

        return files.Select(f => f.Path.LocalPath).ToList();
    }

    private static string? PathOf(IReadOnlyList<string> paths) => paths.FirstOrDefault();

    private static string? PathOf(IReadOnlyList<IStorageFolder> folders) =>
        folders.Count >= 1 ? folders[0].Path.LocalPath : null;

    private static async Task<IStorageFolder?> StartAsync(IStorageProvider storage, string?[] candidates)
        => FirstExisting(candidates) is { } path ? await storage.TryGetFolderFromPathAsync(path) : null;

    /// <summary>
    /// The first candidate that is a folder on disk. A path that was never configured, or points at
    /// a drive that is not plugged in, is not a place a dialog can open in.
    /// </summary>
    internal static string? FirstExisting(params string?[] candidates) =>
        candidates.FirstOrDefault(p => !string.IsNullOrEmpty(p) && Directory.Exists(p));
}
