using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Services;
using CatModManager.PluginSdk;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Services;

/// <summary>A repeat that fails says why, whatever cleaning up after it does.</summary>
[Integration]
public sealed class RepeatFailureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cmm-repeatfail-" + Path.GetRandomFileName());

    private readonly ModManagementService _management =
        new(new CannotDelete(), new MockLogService(), new LibArchiveExtractor());

    public RepeatFailureTests() => Directory.CreateDirectory(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Fact]
    public async Task ACancelledExtractionIsWhatComesOut()
    {
        var package = Path.Combine(_root, "package.zip");
        TestArchive.At(package);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _management.RepeatAsync(
            package, "Mod", _root, [new FileMove("a", "a")], ct: new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task AFailedExtractionIsWhatComesOut()
    {
        var package = Path.Combine(_root, "package.zip");
        File.WriteAllText(package, "no archive");

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => _management.RepeatAsync(
            package, "Mod", _root, [new FileMove("a", "a")]));

        Assert.DoesNotContain(CannotDelete.Message, thrown.Message);
    }

    private sealed class CannotDelete : PhysicalFileService, IFileService
    {
        public const string Message = "The folder is in use.";

        void IFileService.DeleteDirectory(string path, bool recursive) => throw new IOException(Message);
    }
}
