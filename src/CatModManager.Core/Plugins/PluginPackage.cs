using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.Hashing;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CatModManager.Core.Plugins;

/// <summary>A <c>.nupkg</c> of a plugin, checked before anything of it is in place.</summary>
internal static partial class PluginPackage
{
    public const string PackageType = "CmmPlugin";
    private const string Content = "plugin/";
    private const long MostUnpackedBytes = 512L * 1024 * 1024;
    private const int MostEntries = 10_000;
    private const int MostIdLength = 100;
    private const int MostVersionLength = 100;

    [GeneratedRegex(@"^[A-Za-z0-9_]+([.-][A-Za-z0-9_]+)*\z")]
    private static partial Regex ValidId();

    [GeneratedRegex(@"^(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?(-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z.-]+)?\z")]
    private static partial Regex ValidVersion();

    /// <summary>The version as folders and records spell it, or null when it is not one.</summary>
    public static string? Normalized(string version)
    {
        var match = ValidVersion().Match(version);
        if (!match.Success || version.Length > MostVersionLength) return null;
        if (Enumerable.Range(1, 4).Any(g => match.Groups[g].Value is { Length: > 0 } n && !int.TryParse(n, out _)))
            return null;

        string Number(int group) => match.Groups[group].Value.TrimStart('0') is { Length: > 0 } digits ? digits : "0";
        var revision = Number(4) == "0" ? "" : "." + Number(4);
        return $"{Number(1)}.{Number(2)}.{Number(3)}{revision}{match.Groups[5].Value}";
    }

    /// <summary>Checks the package and unpacks its plugin into the empty folder.</summary>
    /// <param name="sha512">The base64 SHA-512 its source publishes, or null when there is none.</param>
    /// <returns>The id and the version of the plugin.</returns>
    /// <exception cref="PluginInstallException">The package is refused.</exception>
    public static (string Id, string Version) Extract(
        string package, string? sha512, string folder, HostVersions host, long mostBytes = MostUnpackedBytes)
    {
        try
        {
            using var file = File.OpenRead(package);
            if (sha512 != null && Convert.ToBase64String(SHA512.HashData(file)) != sha512)
                throw new PluginInstallException("The package is not the one published: its SHA-512 differs.");
            file.Position = 0;

            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            if (zip.Entries.Count > MostEntries) throw new PluginInstallException("The package holds too many files.");

            var entries = zip.Entries.Select(entry => (Entry: entry, Path: SafePath(entry.FullName))).ToList();
            if (entries.Select(e => e.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() != entries.Count)
                throw new PluginInstallException("The package names one file twice.");
            var declared = 0L;
            foreach (var (entry, _) in entries)
            {
                if (entry.Length > mostBytes - declared) throw TooLarge();
                declared += entry.Length;
            }

            var nuspecs = entries.Where(e => !e.Path.Contains('/')
                && e.Path.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase)).ToList();
            if (nuspecs.Count != 1) throw new PluginInstallException("This is not a NuGet package.");
            var (id, version) = ReadNuspec(nuspecs[0].Entry);

            var unpacked = 0L;
            foreach (var (entry, path) in entries)
            {
                if (!path.StartsWith(Content, StringComparison.Ordinal) || path.EndsWith('/')) continue;

                var destination = Path.Combine(folder, path[Content.Length..]);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                unpacked = Unpack(entry, destination, unpacked, mostBytes);
            }

            var metadata = PluginFolder.Check(folder, id, host);
            if (Normalized(metadata.Version) != version)
                throw new PluginInstallException(
                    $"The package says it is version {version} and its DLL says {metadata.Version}.");

            return (metadata.Id, version);
        }
        catch (Exception ex) when (ex is not (PluginInstallException or OutOfMemoryException))
        {
            throw new PluginInstallException("The package could not be read: " + ex.Message, ex);
        }
    }

    private static PluginInstallException TooLarge() => new("The package unpacks to too much.");

    private static string SafePath(string name)
    {
        var path = Uri.UnescapeDataString(name);
        var segments = (path.EndsWith('/') ? path[..^1] : path).Split('/');
        if (segments.Any(s => s is "" or "." or "..") || path.Any(c => c is '\\' or ':' || char.IsControl(c)))
            throw new PluginInstallException($"The package holds a path that is not allowed: '{name}'.");
        return path;
    }

    /// <summary>Counts what comes out, since what the package declares need not be true.</summary>
    private static long Unpack(ZipArchiveEntry entry, string destination, long before, long most)
    {
        using var from = entry.Open();
        using var to = new FileStream(destination, FileMode.CreateNew);
        var buffer = new byte[81920];
        var checksum = new Crc32();
        long written = 0;
        int read;
        while ((read = from.Read(buffer)) > 0)
        {
            written += read;
            if (before + written > most) throw TooLarge();
            checksum.Append(buffer.AsSpan(0, read));
            to.Write(buffer, 0, read);
        }
        // The declared size cuts short what is read, which only the checksum then tells.
        if (written != entry.Length || checksum.GetCurrentHashAsUInt32() != entry.Crc32)
            throw new PluginInstallException($"The package gives a false size or checksum for '{entry.FullName}'.");
        return before + written;
    }

    private static (string Id, string Version) ReadNuspec(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        var metadata = XDocument.Load(stream).Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "metadata")
            ?? throw new PluginInstallException("The package has no metadata.");

        IEnumerable<XElement> Named(string name) => metadata.Descendants().Where(e => e.Name.LocalName == name);
        string Value(string name) => Named(name).FirstOrDefault()?.Value.Trim() ?? "";

        var id = Value("id");
        if (id.Length > MostIdLength || !ValidId().IsMatch(id))
            throw new PluginInstallException($"'{id}' is not a package id.");
        var version = Normalized(Value("version"))
            ?? throw new PluginInstallException($"'{Value("version")}' is not a version.");
        if (!Named("packageType").Any(type => (string?)type.Attribute("name") == PackageType))
            throw new PluginInstallException($"{id} is not a CMM plugin: its package type is not {PackageType}.");

        var dependencies = Named("dependency").Select(d => (string?)d.Attribute("id") ?? "")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (dependencies.Count != 1 || !dependencies[0].Equals(SharedLibraries.Sdk, StringComparison.OrdinalIgnoreCase))
            throw new PluginInstallException($"A plugin depends on {SharedLibraries.Sdk} and nothing else.");

        return (id, version);
    }
}
