using System.Globalization;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Cadenza.Desktop.Converters;

/// <summary>Converts an HTTPS artwork URL to a decoded bitmap. The optional parameter is the decode width.</summary>
public sealed class ArtworkConverter : IValueConverter
{
    private const int CacheLimit = 128;
    private const int MinDecodeWidth = 64;
    private const int MaxDecodeWidth = 360;
    private const int RecentLimit = 48;

    // UI-thread-only weak cache: reuses live decoded artwork without retaining offscreen bitmaps.
    // Both the key set and the eviction queue have a fixed bound.
    private static readonly Dictionary<(string Url, int Width), WeakReference<BitmapImage>> _cache = [];
    private static readonly Queue<(string Url, int Width)> _cacheOrder = [];

    // Strong references to the most recently used artwork, so cards scrolled just out of view don't lose their
    // decoded bitmap and re-download it when scrolled back. 48 covers at the largest size is about 25 MB.
    private static readonly LinkedList<BitmapImage> _recent = [];
    private static readonly Dictionary<BitmapImage, LinkedListNode<BitmapImage>> _recentNodes = [];

    public object? Convert(object value, Type targetType, object parameter, string language)
    {
        var width = parameter is string text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : MaxDecodeWidth;

        return value is string url ? GetArtwork(url, width) : null;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();

    public static BitmapImage? GetArtwork(string url, int width = MaxDecodeWidth)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return null;

        width = Math.Clamp(width, MinDecodeWidth, MaxDecodeWidth);
        var key = (url, width);
        if (_cache.TryGetValue(key, out var reference) && reference.TryGetTarget(out var live))
        {
            KeepRecent(live);
            return live;
        }

        var bitmap = new BitmapImage { DecodePixelWidth = width, UriSource = uri };
        if (!_cache.ContainsKey(key))
        {
            if (_cache.Count == CacheLimit)
                _cache.Remove(_cacheOrder.Dequeue());

            _cacheOrder.Enqueue(key);
        }

        _cache[key] = new WeakReference<BitmapImage>(bitmap);
        KeepRecent(bitmap);

        return bitmap;
    }

    private static void KeepRecent(BitmapImage bitmap)
    {
        if (_recentNodes.TryGetValue(bitmap, out var node))
        {
            _recent.Remove(node);
            _recent.AddFirst(node);
            return;
        }

        _recentNodes[bitmap] = _recent.AddFirst(bitmap);
        if (_recent.Count > RecentLimit)
        {
            _recentNodes.Remove(_recent.Last!.Value);
            _recent.RemoveLast();
        }
    }
}
