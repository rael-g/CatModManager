using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using CatModManager.Core.Services.Downloads;
using CatModManager.Tests.Support;
using Xunit;

namespace CatModManager.Tests.Core.Downloads;

[Integration]
public sealed class FileTransferTests : IDisposable
{
    private readonly TempPathService _paths = new();
    private readonly LocalServer _server = new();
    private readonly HttpClient _http = new();
    private readonly string _part;

    public FileTransferTests() => _part = Path.Combine(_paths.BaseDataPath, "file.part");

    [Fact]
    public async Task TheWholeContentIsWritten()
    {
        _server.At("a").Release();

        await new FileTransfer(_http).DownloadAsync(_server.Url("a"), _part, _ => { }, CancellationToken.None);

        Assert.Equal("content", File.ReadAllText(_part));
    }

    [Fact]
    public async Task TheHashesOfWhatWasWrittenComeBack()
    {
        _server.At("a").Release();

        var hashes = await new FileTransfer(_http).DownloadAsync(_server.Url("a"), _part, _ => { }, CancellationToken.None);

        var written = File.ReadAllBytes(_part);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(written)), hashes.Sha256);
        Assert.Equal(Convert.ToHexStringLower(MD5.HashData(written)), hashes.Md5);
    }

    [Fact]
    public async Task ABrokenTransferLeavesNoFile()
    {
        _server.At("a").Break();

        await Assert.ThrowsAnyAsync<Exception>(() =>
            new FileTransfer(_http).DownloadAsync(_server.Url("a"), _part, _ => { }, CancellationToken.None));

        Assert.False(File.Exists(_part));
    }

    [Fact]
    public async Task AServerThatStopsSendingFailsTheTransfer()
    {
        _server.At("a");
        var transfer = new FileTransfer(_http, silence: TimeSpan.FromMilliseconds(50));

        var failure = await Assert.ThrowsAsync<IOException>(() => transfer
            .DownloadAsync(_server.Url("a"), _part, _ => { }, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Contains("nothing", failure.Message);
        Assert.False(File.Exists(_part));
    }

    [Theory]
    [InlineData("file:///etc/hostname")]
    [InlineData("ftp://127.0.0.1/a")]
    public async Task OnlyWebAddressesAreRead(string url)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new FileTransfer(_http).DownloadAsync(url, _part, _ => { }, CancellationToken.None));
    }

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
        _paths.Dispose();
    }
}
