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

    private readonly HttpClient _http;

    public FileTransfer(HttpClient http) => _http = http;

    /// <summary>
    /// Writes to <paramref name="partPath"/>, which is deleted unless the whole content arrived.
    /// The address may carry a key, so no exception message repeats it.
    /// </summary>
    /// <param name="progress">Percent, only when the server says the size.</param>
    public async Task DownloadAsync(string url, string partPath, Action<double> progress, CancellationToken ct)
    {
        if (!IsWeb(url)) throw new InvalidOperationException("Only http and https addresses can be downloaded.");

        var complete = false;
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                throw new IOException($"The server answered {(int)response.StatusCode}.");

            var total = response.Content.Headers.ContentLength;
            long received = 0;

            await using (var source = await response.Content.ReadAsStreamAsync(ct))
            await using (var target = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    received += read;
                    if (total > 0) progress(100d * received / total.Value);
                }
            }

            if (received < total) throw new IOException("The connection closed before the file was complete.");
            complete = true;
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
