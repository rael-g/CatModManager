using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CatModManager.Tests.Support;

/// <summary>
/// An HTTP server on localhost whose answers the test releases, so that nothing has to wait for time
/// to pass.
/// </summary>
public sealed class LocalServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _closing = new();
    private readonly ConcurrentDictionary<string, Page> _pages = new();

    public LocalServer()
    {
        _listener.Start();
        _ = AcceptAsync();
    }

    public string Url(string path) => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/{path}";

    public List<string> Requested { get; } = [];

    public Page At(string path) => _pages.GetOrAdd("/" + path, _ => new Page());

    private async Task AcceptAsync()
    {
        try
        {
            while (true) _ = ServeAsync(await _listener.AcceptTcpClientAsync(_closing.Token));
        }
        catch (OperationCanceledException) { }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            var head = new StringBuilder();
            var buffer = new byte[4096];
            while (!head.ToString().Contains("\r\n\r\n"))
            {
                var read = await stream.ReadAsync(buffer, _closing.Token);
                if (read == 0) return;
                head.Append(Encoding.ASCII.GetString(buffer, 0, read));
            }

            var path = head.ToString().Split(' ')[1];
            var page = _pages.GetOrAdd(path, _ => new Page());
            lock (Requested) Requested.Add(path[1..]);
            page.Asked.TrySetResult();

            var body = page.Bytes ?? Encoding.UTF8.GetBytes(page.Body);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {page.Status} X\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), _closing.Token);
            await stream.WriteAsync(body.AsMemory(0, body.Length / 2), _closing.Token);

            await page.Gate.Task.WaitAsync(_closing.Token);
            if (!page.Broken) await stream.WriteAsync(body.AsMemory(body.Length / 2), _closing.Token);
        }
        catch (Exception ex) when (ex is System.IO.IOException or OperationCanceledException) { }
    }

    public void Dispose()
    {
        _closing.Cancel();
        _listener.Stop();
    }

    /// <summary>One address. Half of the body is sent at once, the rest when released.</summary>
    public sealed class Page
    {
        public string Body { get; set; } = "content";
        /// <summary>Sent in place of the body when set.</summary>
        public byte[]? Bytes { get; set; }
        public int Status { get; set; } = 200;
        public bool Broken { get; private set; }
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => Gate.TrySetResult();

        /// <summary>Closes the connection with half of the body sent.</summary>
        public void Break()
        {
            Broken = true;
            Gate.TrySetResult();
        }
    }
}
