using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.Core.Services.Downloads;

/// <summary>Writes the content of an http or https address to a file.</summary>
public sealed class FileTransfer
{
    private const int BufferSize = 81920;
    private static readonly TimeSpan DefaultSilence = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;
    private readonly TimeSpan _silence;

    /// <param name="silence">How long the server may send nothing before the transfer fails.</param>
    public FileTransfer(HttpClient http, TimeSpan? silence = null)
    {
        _http = http;
        _silence = silence ?? DefaultSilence;
    }

    /// <summary>
    /// Writes to <paramref name="partPath"/>, which is deleted unless the whole content arrived.
    /// The address may carry a key, so no exception message repeats it.
    /// </summary>
    /// <param name="progress">Percent, only when the server says the size.</param>
    /// <returns>The hashes of what was written.</returns>
    public async Task<FileHashes> DownloadAsync(string url, string partPath, Action<double> progress, CancellationToken ct)
    {
        if (!IsWeb(url)) throw new InvalidOperationException("Only http and https addresses can be downloaded.");

        var complete = false;
        using var hashes = new ContentHashes();
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            waiting.CancelAfter(_silence);
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, waiting.Token);
            if (!response.IsSuccessStatusCode)
                throw new IOException($"The server answered {(int)response.StatusCode}.");

            var total = response.Content.Headers.ContentLength;
            long received = 0;

            await using (var source = await response.Content.ReadAsStreamAsync(waiting.Token))
            await using (var target = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[BufferSize];
                while (true)
                {
                    waiting.CancelAfter(_silence);
                    var read = await source.ReadAsync(buffer, waiting.Token);
                    waiting.CancelAfter(Timeout.InfiniteTimeSpan);
                    if (read == 0) break;

                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    hashes.Append(buffer.AsSpan(0, read));
                    received += read;
                    if (total > 0) progress(100d * received / total.Value);
                }
            }

            if (received < total) throw new IOException("The connection closed before the file was complete.");
            complete = true;
            return hashes.Finish();
        }
        catch (OperationCanceledException) when (waiting.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new IOException($"The server sent nothing for {_silence.TotalSeconds:0} seconds.");
        }
        finally
        {
            if (!complete) File.Delete(partPath);
        }
    }

    public static bool IsWeb(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
