using System.IO;
using System.Buffers.Binary;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SearchWin.Models;

namespace SearchWin.Services;

internal sealed class FaviconService
{
    private readonly SemaphoreSlim _iconSlots = new(3);
    private readonly Dictionary<WebView2, int> _iconRequests = new();

    private bool _closing;

    internal void Stop() => _closing = true;

    internal async Task UpdateAsync(BrowserTab tab)
    {
        var view = tab.WebView;
        if (_closing || !tab.UseFavicon || view?.CoreWebView2 == null) return;
        if (_iconRequests.TryGetValue(view, out int pending))
        {
            _iconRequests[view] = pending + 1;
            return;
        }

        _iconRequests[view] = 1;
        await _iconSlots.WaitAsync();
        try
        {
            while (!_closing && tab.WebView == view && tab.UseFavicon)
            {
                int version = _iconRequests[view];
                var source = view.Source;
                using var stream = await view.CoreWebView2.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (_closing || tab.WebView != view) return;
                BitmapImage? icon = null;
                if (stream != null)
                {
                    if (stream.CanSeek) stream.Position = 0;
                    using var buffer = new MemoryStream();
                    byte[] chunk = new byte[8192];
                    const int maxBytes = 256 * 1024;
                    while (buffer.Length <= maxBytes)
                    {
                        int read = stream.Read(chunk, 0, chunk.Length);
                        if (read == 0) break;
                        buffer.Write(chunk, 0, read);
                    }
                    if (buffer.Length is > 0 and <= maxBytes)
                        icon = await Task.Run(() => DecodeFavicon(buffer));
                }

                if (_iconRequests[view] != version) continue;
                if (!_closing && tab.WebView == view && tab.UseFavicon && view.Source == source)
                    tab.FaviconSource = icon;
                break;
            }
        }
        finally
        {
            _iconRequests.Remove(view);
            _iconSlots.Release();
        }
    }

    internal static BitmapImage? DecodeFavicon(MemoryStream png)
    {
        // Comprobar las dimensiones IHDR antes de que WPF reserve memoria para los píxeles.
        var bytes = png.GetBuffer().AsSpan(0, (int)png.Length);
        if (bytes.Length < 33 || BinaryPrimitives.ReadUInt64BigEndian(bytes) != 0x89504E470D0A1A0AUL ||
            !bytes.Slice(12, 4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]) is 0 or > 1024 ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]) is 0 or > 1024)
            return null;

        png.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 32;
        image.DecodePixelHeight = 32;
        image.StreamSource = png;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
