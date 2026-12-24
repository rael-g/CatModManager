using System.Collections.Generic;
using System.Threading.Tasks;
using CatModManager.Core.Models;
using CatModManager.Core.Services;

namespace CatModManager.Tests.Support;

/// <summary>A scanner whose next scan waits while a test holds it.</summary>
public sealed class GatedModScanner(IModScanner inner) : IModScanner
{
    private TaskCompletionSource? _next;
    private TaskCompletionSource? _held;

    public void HoldNext() => _next = new TaskCompletionSource();
    public void Release() => _held?.SetResult();

    public async Task<IEnumerable<Mod>> ScanDirectoryAsync(string directoryPath)
    {
        if (_next is { } gate)
        {
            _held = gate;
            _next = null;
            await gate.Task;
        }

        return await inner.ScanDirectoryAsync(directoryPath);
    }
}
