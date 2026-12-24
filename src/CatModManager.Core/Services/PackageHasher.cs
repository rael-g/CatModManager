using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Models;

namespace CatModManager.Core.Services;

/// <summary>SHA-256 and MD5 of the same bytes, fed as they pass.</summary>
public sealed class ContentHashes : IDisposable
{
    private readonly IncrementalHash _sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly IncrementalHash _md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

    public void Append(ReadOnlySpan<byte> bytes)
    {
        _sha256.AppendData(bytes);
        _md5.AppendData(bytes);
    }

    public FileHashes Finish() => new(
        Convert.ToHexStringLower(_sha256.GetHashAndReset()),
        Convert.ToHexStringLower(_md5.GetHashAndReset()));

    public void Dispose()
    {
        _sha256.Dispose();
        _md5.Dispose();
    }
}

public sealed record FileHashes(string Sha256, string Md5);

/// <summary>
/// The hashes of packages. A file is read once: what was read is kept under its name, size and
/// modification time.
/// </summary>
public sealed class PackageHasher
{
    private const int BufferSize = 1 << 20;

    private readonly AppDatabase _db;

    public PackageHasher(AppDatabase db) => _db = db;

    /// <summary>Reads off the caller's thread.</summary>
    public Task<InstallPackage> IdentifyAsync(string path, CancellationToken ct = default) => Task.Run(async () =>
    {
        var file = new FileInfo(path);
        var (name, size, modified) = (file.Name, file.Length, file.LastWriteTimeUtc.Ticks);
        if (Known(name, size, modified) is { } known) return new InstallPackage(name, size, known.Sha256, known.Md5);

        using var hashes = new ContentHashes();
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                         BufferSize, FileOptions.SequentialScan | FileOptions.Asynchronous))
        {
            var buffer = new byte[BufferSize];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0) hashes.Append(buffer.AsSpan(0, read));
        }

        var computed = hashes.Finish();
        Keep(name, size, modified, computed);
        return new InstallPackage(name, size, computed.Sha256, computed.Md5);
    }, ct);

    /// <summary>Records the hashes of a file whose content the caller has just seen whole.</summary>
    public void Remember(string path, FileHashes hashes)
    {
        var file = new FileInfo(path);
        Keep(file.Name, file.Length, file.LastWriteTimeUtc.Ticks, hashes);
    }

    private FileHashes? Known(string name, long size, long modified)
    {
        using var conn = _db.Open();
        using var cmd  = conn.CreateCommand();
        cmd.CommandText = "SELECT sha256, md5 FROM package_hashes WHERE file_name = @n AND size = @s AND modified = @m";
        cmd.Parameters.AddWithValue("@n", name);
        cmd.Parameters.AddWithValue("@s", size);
        cmd.Parameters.AddWithValue("@m", modified);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new FileHashes(reader.GetString(0), reader.GetString(1)) : null;
    }

    private void Keep(string name, long size, long modified, FileHashes hashes)
    {
        using var conn = _db.Open();
        Db.Execute(conn, null, """
            INSERT OR REPLACE INTO package_hashes (file_name, size, modified, sha256, md5)
            VALUES (@n, @s, @m, @sha, @md5)
            """,
            ("@n", name), ("@s", size), ("@m", modified), ("@sha", hashes.Sha256), ("@md5", hashes.Md5));
    }
}
