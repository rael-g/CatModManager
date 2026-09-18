using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace CatModManager.Theme;

/// <summary>
/// A picture that lives on the web, shown once it arrives and never blocking on it.
///
/// Decoded bitmaps are shared between every instance asking for the same address, which is what makes
/// a list of cards affordable: scrolling back to a card already seen costs nothing, and the same
/// thumbnail on two screens is one download.
///
/// A failure is silent by design. This is decoration next to text that already says what the thing
/// is, and an error box in its place would be louder than the picture it replaces.
/// </summary>
public class CmmRemoteImage : Border
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly ConcurrentDictionary<string, Task<Bitmap?>> Cache = new();

    private readonly Image _image = new() { Stretch = Stretch.UniformToFill };

    /// <param name="url">Where the picture is. Blank leaves the placeholder showing.</param>
    public CmmRemoteImage(string? url)
    {
        ClipToBounds = true;
        Background   = CmmPalette.Brushes.SurfaceBg;
        CornerRadius = new Avalonia.CornerRadius(4);
        Child        = _image;

        if (!string.IsNullOrWhiteSpace(url)) _ = ShowAsync(url);
    }

    private async Task ShowAsync(string url)
    {
        var bitmap = await Cache.GetOrAdd(url, DownloadAsync);
        if (bitmap == null) return;

        await Dispatcher.UIThread.InvokeAsync(() => _image.Source = bitmap);
    }

    /// <summary>
    /// Fetches and decodes one address. Null for anything that goes wrong, cached like a success —
    /// a thumbnail that is not there will not be there on the next scroll either.
    /// </summary>
    private static async Task<Bitmap?> DownloadAsync(string url)
    {
        try
        {
            var bytes = await Http.GetByteArrayAsync(url);
            return new Bitmap(new MemoryStream(bytes));
        }
        catch
        {
            return null;
        }
    }
}
