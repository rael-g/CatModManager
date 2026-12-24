using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

[Integration]
public sealed class PackageHasherTests : IDisposable
{
    private const string Sha256OfAbc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
    private const string Md5OfAbc = "900150983cd24fb0d6963f7d28e17f72";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-hash-" + Path.GetRandomFileName());
    private readonly PackageHasher _hasher;
    private readonly string _package;

    public PackageHasherTests()
    {
        Directory.CreateDirectory(_root);
        _hasher = new PackageHasher(new AppDatabase(new TempPathService(_root)));
        _package = Path.Combine(_root, "mod.zip");
        File.WriteAllText(_package, "abc");
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public async Task APackageIsNamedByItsFileNameSizeAndBothHashes()
    {
        var package = await _hasher.IdentifyAsync(_package);

        Assert.Equal(("mod.zip", 3L, Sha256OfAbc, Md5OfAbc),
                     (package.FileName, package.Size!.Value, package.Sha256, package.Md5));
    }

    [Fact]
    public async Task APackageIsReadAgainOnlyWhenItsSizeOrTimeChanged()
    {
        var written = File.GetLastWriteTimeUtc(_package);
        var first = await _hasher.IdentifyAsync(_package);
        File.WriteAllText(_package, "xyz");
        File.SetLastWriteTimeUtc(_package, written);

        Assert.Equal(first, await _hasher.IdentifyAsync(_package));

        File.SetLastWriteTimeUtc(_package, written.AddSeconds(1));
        Assert.NotEqual(first.Sha256, (await _hasher.IdentifyAsync(_package)).Sha256);
    }

    [Fact]
    public async Task ACancelledReadRecordsNothing()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _hasher.IdentifyAsync(_package, new CancellationToken(canceled: true)));
    }
}
