using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Cadenza.Core.Exceptions;
using Cadenza.Core.Interfaces;
using Cadenza.Core.Models;
using Cadenza.Core.Models.Recommendations;

namespace Cadenza.Core.Services.Spotify;

/// <summary>
/// Spotify Web API client for library metadata. Requests are serialized; an expired token is refreshed
/// once, and short rate limits are retried after Spotify's Retry-After delay.
/// </summary>
public sealed class SpotifyApi : ISpotifyApi
{
    /// <summary>Items requested per page.</summary>
    public const int PageSize = 10;

    /// <summary>Largest page Spotify allows for top items, recent plays and saved tracks.</summary>
    public const int MaxPageSize = 50;

    private const string BaseUrl = "https://api.spotify.com/v1/";
    private const int MaxRateLimitRetries = 2;
    private const int PreferredArtworkWidth = 300;
    private const int SpotifyIdLength = 22;
    private static readonly TimeSpan _maxRetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _defaultRetryDelay = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly HttpClient _http;
    private readonly ISpotifyAuth _auth;

    public SpotifyApi(HttpClient http, ISpotifyAuth auth)
    {
        _http = http;
        _auth = auth;
    }

    public Task<Page<Track>> SearchAsync(string query, int offset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var route = Route($"search?q={Uri.EscapeDataString(query.Trim())}&type=track&limit={PageSize}&offset={offset}");

        return TrackPageAsync(route, offset, container: "tracks", wrapped: false, cancellationToken);
    }

    public Task<Page<Track>> SavedTracksAsync(int offset, CancellationToken cancellationToken) =>
        TrackPageAsync(Route($"me/tracks?limit={PageSize}&offset={offset}"), offset, container: null, wrapped: true, cancellationToken);

    public Task<Page<Track>> PlaylistTracksAsync(string id, int offset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (id.Length != SpotifyIdLength || id.Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw new ArgumentException("Invalid playlist ID.", nameof(id));

        return TrackPageAsync(Route($"playlists/{id}/items?limit={PageSize}&offset={offset}"), offset, container: null, wrapped: true, cancellationToken);
    }

    public async Task<Page<Playlist>> PlaylistsAsync(int offset, CancellationToken cancellationToken)
    {
        using var document = await GetAsync(Route($"me/playlists?limit={PageSize}&offset={offset}"), cancellationToken);
        var root = document.RootElement;
        var result = new List<Playlist>();
        foreach (var item in root.GetProperty("items").EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                continue;

            // Spotify renamed "tracks" to "items" in 2026; accept either.
            var count = 0;
            if ((item.TryGetProperty("items", out var items) || item.TryGetProperty("tracks", out items)) &&
                items.ValueKind == JsonValueKind.Object &&
                items.TryGetProperty("total", out var total))
                count = total.GetInt32();

            var owner = item.TryGetProperty("owner", out var ownerElement) ? Text(ownerElement, "display_name") : "";
            result.Add(new Playlist(Text(item, "id"), Text(item, "name"), count, Artwork(item), owner));
        }

        return new Page<Playlist>(result, offset, HasMore(root));
    }

    /// <summary>The listener's top artists for a time range (needs the user-top-read scope).</summary>
    public async Task<IReadOnlyList<ArtistRef>> TopArtistsAsync(TimeRange range, CancellationToken cancellationToken)
    {
        using var document = await GetAsync(Route($"me/top/artists?limit={MaxPageSize}&time_range={RangeName(range)}"), cancellationToken);

        return document.RootElement.GetProperty("items").EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.Object && Text(item, "name").Length > 0)
            .Select(item => new ArtistRef(Text(item, "id"), Text(item, "name")))
            .ToArray();
    }

    /// <summary>The listener's top tracks for a time range (needs the user-top-read scope).</summary>
    public async Task<IReadOnlyList<Track>> TopTracksAsync(TimeRange range, CancellationToken cancellationToken)
    {
        using var document = await GetAsync(Route($"me/top/tracks?limit={MaxPageSize}&time_range={RangeName(range)}"), cancellationToken);

        return ParseItems(document.RootElement, trackProperty: null, timeProperty: null).Select(item => item.Track).ToArray();
    }

    /// <summary>Up to 50 recently played tracks (needs the user-read-recently-played scope).</summary>
    public async Task<IReadOnlyList<DatedTrack>> RecentlyPlayedAsync(CancellationToken cancellationToken)
    {
        using var document = await GetAsync(Route($"me/player/recently-played?limit={MaxPageSize}"), cancellationToken);

        return ParseItems(document.RootElement, "track", "played_at").Select(item => new DatedTrack(item.Track, item.At)).ToArray();
    }

    /// <summary>The most recently saved tracks with the date each was saved, up to <paramref name="max"/>.</summary>
    public async Task<IReadOnlyList<DatedTrack>> SavedTracksWithDatesAsync(int max, CancellationToken cancellationToken)
    {
        var result = new List<DatedTrack>();
        for (var offset = 0; offset < max; offset += MaxPageSize)
        {
            using var document = await GetAsync(Route($"me/tracks?limit={MaxPageSize}&offset={offset}"), cancellationToken);
            result.AddRange(ParseItems(document.RootElement, "track", "added_at").Select(item => new DatedTrack(item.Track, item.At)));
            if (!HasMore(document.RootElement))
                break;
        }

        return result.Take(max).ToArray();
    }

    /// <summary>Tracks credited to an artist, found through search (artist top-tracks is restricted for new apps).</summary>
    public async Task<IReadOnlyList<Track>> SearchArtistTracksAsync(string artistName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artistName);
        var query = Uri.EscapeDataString($"artist:\"{artistName.Replace("\"", "", StringComparison.Ordinal)}\"");
        using var document = await GetAsync(Route($"search?q={query}&type=track&limit={PageSize}"), cancellationToken);

        return ParseItems(document.RootElement.GetProperty("tracks"), trackProperty: null, timeProperty: null)
            .Select(item => item.Track)
            .ToArray();
    }

    /// <summary>One track by ID; used to show tracks friends share, which arrive as IDs only.</summary>
    public async Task<Track> TrackAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (id.Length != SpotifyIdLength || id.Any(c => !char.IsAsciiLetterOrDigit(c)))
            throw new ArgumentException("Invalid track ID.", nameof(id));

        using var document = await GetAsync(Route($"tracks/{id}"), cancellationToken);

        return ParseTrack(document.RootElement);
    }

    public void Dispose() => _requestGate.Dispose();

    private static string RangeName(TimeRange range) => range switch
    {
        TimeRange.ShortTerm => "short_term",
        TimeRange.MediumTerm => "medium_term",
        _ => "long_term"
    };

    private static string Route(FormattableString route) => FormattableString.Invariant(route);

    /// <param name="container">Property that holds the page (search wraps results in "tracks").</param>
    /// <param name="wrapped">Whether each item nests its track under "track" or "item".</param>
    private async Task<Page<Track>> TrackPageAsync(string route, int offset, string? container, bool wrapped, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        using var document = await GetAsync(route, cancellationToken);
        var root = container is null ? document.RootElement : document.RootElement.GetProperty(container);
        var tracks = new List<Track>();
        foreach (var value in root.GetProperty("items").EnumerateArray())
        {
            var item = value;
            if (wrapped && !value.TryGetProperty("track", out item) && !value.TryGetProperty("item", out item))
                continue;

            // Skip episodes, local files and removed tracks.
            if (item.ValueKind != JsonValueKind.Object || Text(item, "type") != "track" || Text(item, "id").Length == 0)
                continue;

            tracks.Add(ParseTrack(item));
        }

        return new Page<Track>(tracks, offset, HasMore(root));
    }

    private static Track ParseTrack(JsonElement item)
    {
        var artists = item.GetProperty("artists").EnumerateArray().ToArray();
        var album = item.GetProperty("album");
        var id = Text(item, "id");

        return new Track(
            id,
            Text(item, "name"),
            string.Join(", ", artists.Select(artist => Text(artist, "name"))),
            artists.Length > 0 ? Text(artists[0], "id") : "",
            Text(album, "name"),
            item.GetProperty("duration_ms").GetInt32(),
            $"https://open.spotify.com/track/{id}",
            item.TryGetProperty("explicit", out var explicitContent) && explicitContent.ValueKind == JsonValueKind.True,
            Artwork(album),
            artists.Length > 0 ? Text(artists[0], "name") : "");
    }

    /// <summary>Parses an "items" array, keeping valid tracks and an optional timestamp property per item.</summary>
    private static List<(Track Track, DateTimeOffset At)> ParseItems(JsonElement root, string? trackProperty, string? timeProperty)
    {
        var result = new List<(Track, DateTimeOffset)>();
        foreach (var value in root.GetProperty("items").EnumerateArray())
        {
            var item = value;
            if (trackProperty is not null && !value.TryGetProperty(trackProperty, out item))
                continue;

            if (item.ValueKind != JsonValueKind.Object || Text(item, "type") != "track" || Text(item, "id").Length == 0)
                continue;

            var at = timeProperty is not null && DateTimeOffset.TryParse(
                Text(value, timeProperty), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
                ? parsed
                : DateTimeOffset.MinValue;
            result.Add((ParseTrack(item), at));
        }

        return result;
    }

    private async Task<JsonDocument> GetAsync(string route, CancellationToken cancellationToken)
    {
        await _requestGate.WaitAsync(cancellationToken);
        try
        {
            var refreshed = false;
            for (var attempt = 0; ; attempt++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + route);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _auth.GetAccessTokenAsync(forceRefresh: false, cancellationToken));
                using var response = await _http.SendAsync(request, cancellationToken);
                if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
                {
                    await _auth.GetAccessTokenAsync(forceRefresh: true, cancellationToken);
                    refreshed = true;
                    continue;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < MaxRateLimitRetries)
                {
                    await DelayForRetryAsync(response, cancellationToken);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                    throw new SpotifyApiException(ErrorMessage(response.StatusCode), (int)response.StatusCode);

                return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            }
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private static async Task DelayForRetryAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var retryAfter = response.Headers.RetryAfter;
        var delay = retryAfter?.Delta
            ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : _defaultRetryDelay);

        // Long rate limits are reported instead of holding the request gate.
        if (delay > _maxRetryDelay)
            throw new SpotifyApiException(ErrorMessage(HttpStatusCode.TooManyRequests), (int)HttpStatusCode.TooManyRequests);

        await Task.Delay(delay < TimeSpan.Zero ? TimeSpan.Zero : delay, cancellationToken);
    }

    private static string ErrorMessage(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => "Spotify sign-in expired. Reconnect in Settings.",
        HttpStatusCode.Forbidden => "Spotify denied this request. Your Spotify account may not be on Cadenza's tester list yet, or this feature isn't open to the app.",
        HttpStatusCode.TooManyRequests => "Spotify is rate limiting requests. Please try again later.",
        _ => "Spotify could not complete this request. Please retry."
    };

    /// <summary>Picks the smallest HTTPS image at least 300px wide, else the largest available.</summary>
    private static string Artwork(JsonElement item)
    {
        if (!item.TryGetProperty("images", out var images) || images.ValueKind != JsonValueKind.Array)
            return "";

        return images.EnumerateArray()
            .Where(image => image.ValueKind == JsonValueKind.Object)
            .Select(image => (Url: Text(image, "url"), Width: ImageWidth(image)))
            .Where(image => Uri.TryCreate(image.Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            .OrderBy(image => image.Width >= PreferredArtworkWidth ? 0 : 1)
            .ThenBy(image => image.Width >= PreferredArtworkWidth ? image.Width : -image.Width)
            .Select(image => image.Url)
            .FirstOrDefault() ?? "";
    }

    private static int ImageWidth(JsonElement image) =>
        image.TryGetProperty("width", out var width) && width.ValueKind == JsonValueKind.Number && width.TryGetInt32(out var size)
            ? size
            : 0;

    private static string Text(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static bool HasMore(JsonElement item) =>
        item.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.String;
}
