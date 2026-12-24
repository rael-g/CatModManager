using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using CatModManager.PluginSdk;

namespace CatModManager.Core.Recipes;

/// <param name="Files">The entries other than recipe.json.</param>
public sealed record ReadRecipe(Recipe Recipe, IReadOnlyList<string> Files, long UnpackedBytes);

/// <summary>
/// The <c>.cmmrecipe</c> file: a zip with recipe.json and what goes with it. A recipe comes from a
/// stranger, so reading trusts nothing.
/// </summary>
public static class RecipeArchive
{
    public const string JsonEntry = "recipe.json";
    public const string OverridesFolder = "files/";
    public const string LocalFolder = RecipeAttachment.LocalFolder;

    private const int UnixTypeMask = 0xF000;
    private const int UnixFile = 0x8000;
    private const int UnixDirectory = 0x4000;
    private const int FirstZipYear = 1980;
    private const int LastZipYear = 2107;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowDuplicateProperties = false,
        WriteIndented = true,
    };

    /// <summary>Writes the whole file or none of it. Cancelled, it writes none.</summary>
    /// <exception cref="RecipeException">The recipe or an attachment could not be read back.</exception>
    public static void Write(string path, Recipe recipe, IReadOnlyList<RecipeAttachment>? attachments = null,
        CancellationToken cancellation = default)
    {
        attachments ??= [];
        var limits = new RecipeLimits(long.MaxValue);
        RecipeRules.Check(recipe, limits);
        var names = attachments.Select(a => a.Entry.Replace('\\', '/')).ToList();
        CheckNames([JsonEntry, .. names], limits);
        CheckLocalFiles(recipe, names);

        var partial = path + ".partial";
        try
        {
            using (var zip = new ZipArchive(new FileStream(partial, FileMode.Create), ZipArchiveMode.Create))
            {
                using (var json = zip.CreateEntry(JsonEntry).Open())
                    JsonSerializer.Serialize(json, recipe, Json);

                foreach (var attachment in attachments)
                    Add(zip, attachment, cancellation);
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(partial, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new RecipeException($"The recipe could not be written: {ex.Message}", ex);
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    private static void Add(ZipArchive zip, RecipeAttachment attachment, CancellationToken cancellation)
    {
        using var from = File.OpenRead(attachment.Path);
        var entry = zip.CreateEntry(attachment.Entry.Replace('\\', '/'));
        var written = File.GetLastWriteTime(attachment.Path);
        if (written.Year is >= FirstZipYear and <= LastZipYear) entry.LastWriteTime = written;

        using var to = entry.Open();
        var buffer = new byte[1 << 16];
        int read;
        while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            to.Write(buffer, 0, read);
        }
    }

    /// <summary>Holds a recipe that did not come from a file to the rules of one that did.</summary>
    /// <exception cref="RecipeException" />
    public static void CheckAnswer(Recipe? recipe, IReadOnlyList<RecipeAttachment>? files, RecipeLimits limits)
    {
        RecipeRules.Require(recipe != null && files != null && files.All(f => f is { Entry: not null, Path: not null }),
                            "it is incomplete");
        CheckFormat(recipe!.Format);
        RecipeRules.Check(recipe, limits);
        RecipeRules.Require(files!.Count < limits.MaxEntries, "it holds too many files");

        var names = files.Select(f => f.Entry.Replace('\\', '/')).ToList();
        CheckNames([JsonEntry, .. names], limits);
        CheckLocalFiles(recipe, names);

        long total = 0;
        foreach (var file in files)
        {
            var on = new FileInfo(file.Path);
            RecipeRules.Require(on.Exists, $"'{file.Entry}' is not there");
            RecipeRules.Require(on.Length <= limits.MaxUnpackedBytes - total, "it unpacks to more than fits");
            total += on.Length;
        }
    }

    private static void CheckFormat(int format)
    {
        if (format > Recipe.CurrentFormat)
            throw new RecipeException("This recipe was made by a newer version of CatModManager. Update to import it.");
    }

    /// <summary>Checks everything, unpacked sizes included, and writes nothing.</summary>
    /// <exception cref="RecipeException" />
    public static ReadRecipe Read(string path, RecipeLimits limits) =>
        Reading(path, limits, (zip, files) =>
        {
            var recipe = Parse(zip, limits);
            long total = 0;
            foreach (var entry in zip.Entries) total = Unpack(entry, Stream.Null, total, limits);

            CheckLocalFiles(recipe, files);
            return new ReadRecipe(recipe, files, total);
        });

    /// <summary>
    /// Writes the entries other than recipe.json into <paramref name="folder"/>, which must be empty
    /// or not there. A refusal leaves it as it was.
    /// </summary>
    /// <exception cref="RecipeException" />
    public static void Extract(string path, string folder, RecipeLimits limits)
    {
        var read = Read(path, limits);
        bool existed = Directory.Exists(folder);
        if (existed && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new RecipeException($"'{folder}' is not empty.");

        var wanted = read.Files.ToHashSet(StringComparer.Ordinal);
        Reading(path, limits, (zip, _) =>
        {
            try
            {
                Directory.CreateDirectory(folder);
                long total = 0;
                foreach (var entry in zip.Entries.Where(e => wanted.Contains(e.FullName.Replace('\\', '/'))))
                {
                    var target = Path.Combine(folder, entry.FullName.Replace('\\', '/'));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using var file = new FileStream(target, FileMode.CreateNew);
                    total = Unpack(entry, file, total, limits);
                }
            }
            catch
            {
                Directory.Delete(folder, recursive: true);
                if (existed) Directory.CreateDirectory(folder);
                throw;
            }
            return true;
        });
    }

    private static T Reading<T>(string path, RecipeLimits limits, Func<ZipArchive, IReadOnlyList<string>, T> read)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            RecipeRules.Require(zip.Entries.Count <= limits.MaxEntries, "it holds too many files");

            foreach (var entry in zip.Entries)
            {
                int type = (entry.ExternalAttributes >> 16) & UnixTypeMask;
                RecipeRules.Require(type is 0 or UnixFile or UnixDirectory, $"'{entry.FullName}' is a link");
            }

            var files = zip.Entries.Select(e => e.FullName.Replace('\\', '/'))
                .Where(n => !n.EndsWith('/')).ToList();
            CheckNames(files, limits);

            long declared = 0;
            foreach (var entry in zip.Entries)
            {
                RecipeRules.Require(entry.Length <= limits.MaxUnpackedBytes - declared, "it unpacks to more than fits");
                declared += entry.Length;
            }

            return read(zip, files.Where(n => n != JsonEntry).ToList());
        }
        catch (InvalidDataException ex)
        {
            throw new RecipeException("This is not a recipe, or it is damaged.", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new RecipeException($"The recipe could not be read: {ex.Message}", ex);
        }
    }

    private static void CheckLocalFiles(Recipe recipe, IReadOnlyList<string> files)
    {
        var held = files.ToHashSet(StringComparer.Ordinal);
        var missing = recipe.Mods.SelectMany(m => m.Packages)
            .Select(p => p.LocalFile?.Replace('\\', '/'))
            .FirstOrDefault(local => local != null && !held.Contains(local));
        RecipeRules.Require(missing == null, $"it does not hold '{missing}'");
    }

    /// <summary>Names compare ignoring case, as games and Windows do.</summary>
    private static void CheckNames(IReadOnlyList<string> names, RecipeLimits limits)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names.Select(n => n.Replace('\\', '/')))
        {
            RecipeRules.CheckPath(name, limits);
            var segments = name.Split('/');
            RecipeRules.Require(!segments.Any(s => s is "" or "."), $"'{name}' is not a plain path");
            RecipeRules.Require(name == JsonEntry || name.StartsWith(OverridesFolder, StringComparison.Ordinal)
                                || name.StartsWith(LocalFolder, StringComparison.Ordinal),
                                $"'{name}' does not belong in a recipe");
            RecipeRules.Require(seen.Add(name), $"'{name}' is in it twice");
            for (int i = 1; i < segments.Length; i++) folders.Add(string.Join('/', segments.Take(i)));
        }

        var both = seen.FirstOrDefault(folders.Contains);
        RecipeRules.Require(both == null, $"'{both}' is both a file and a folder");
    }

    private static Recipe Parse(ZipArchive zip, RecipeLimits limits)
    {
        var entry = zip.Entries.FirstOrDefault(e => e.FullName == JsonEntry);
        RecipeRules.Require(entry != null, $"it has no {JsonEntry}");

        using var bytes = new MemoryStream();
        Unpack(entry!, bytes, 0, limits with { MaxUnpackedBytes = Math.Min(limits.MaxJsonBytes, limits.MaxUnpackedBytes) });

        try
        {
            var json = bytes.ToArray();
            using (var document = JsonDocument.Parse(json))
            {
                int format = 0;
                RecipeRules.Require(document.RootElement.ValueKind == JsonValueKind.Object
                                    && document.RootElement.TryGetProperty("format", out var number)
                                    && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out format),
                                    "it has no format number");
                CheckFormat(format);
            }

            var recipe = JsonSerializer.Deserialize<Recipe>(json, Json)!;
            RecipeRules.Check(recipe, limits);
            return recipe;
        }
        catch (JsonException ex)
        {
            throw new RecipeException("This recipe cannot be used: its recipe.json is broken.", ex);
        }
    }

    /// <summary>Counts what really comes out, since the size an entry declares is only a claim.</summary>
    private static long Unpack(ZipArchiveEntry entry, Stream to, long total, RecipeLimits limits)
    {
        using var from = entry.Open();
        var buffer = new byte[1 << 16];
        int read;
        while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            RecipeRules.Require(total <= limits.MaxUnpackedBytes, "it unpacks to more than fits");
            to.Write(buffer, 0, read);
        }
        return total;
    }
}
