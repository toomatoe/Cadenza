namespace Cadenza.Core.Services.Social;

/// <summary>Recognises and tidies SoundCloud track links (soundcloud.com/artist/track, or on.soundcloud.com short links).</summary>
public static class SoundCloudLinks
{
    public const int MaxLength = 300;

    private const string MainHost = "soundcloud.com";
    private const string ShortHost = "on.soundcloud.com";

    // Paths on soundcloud.com that are pages, not tracks.
    private static readonly HashSet<string> _reservedFirstSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        "discover", "search", "you", "upload", "stream", "settings", "messages", "notifications", "charts", "pages", "terms-of-use", "signin",
    };

    /// <summary>
    /// The link as <c>https://soundcloud.com/artist/track</c> (or the short link as given, without query or fragment),
    /// or null when it isn't a SoundCloud track link.
    /// </summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = value.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0 || !uri.IsDefaultPort)
            return null;

        var host = uri.Host.ToLowerInvariant();
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? normalized = host switch
        {
            ShortHost when segments.Length == 1 && segments[0].All(char.IsAsciiLetterOrDigit) => $"https://{ShortHost}/{segments[0]}",
            MainHost or "www.soundcloud.com" or "m.soundcloud.com" when segments.Length >= 2 && IsTrackPath(segments) =>
                $"https://{MainHost}/{segments[0].ToLowerInvariant()}/{segments[1].ToLowerInvariant()}{SecretPart(segments)}",
            _ => null,
        };

        return normalized is { Length: <= MaxLength } ? normalized : null;
    }

    /// <summary>Whether <paramref name="value"/> is already a tidy link, as <see cref="Normalize"/> returns.</summary>
    public static bool IsNormalized(string value) => Normalize(value) == value;

    /// <summary>The track part of a full link ("night-drive" in soundcloud.com/neon-owls/night-drive); empty for short links.</summary>
    public static string Slug(string link)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Host != MainHost)
            return "";

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        return segments.Length >= 2 ? segments[1] : "";
    }

    // Private tracks are shared as soundcloud.com/artist/track/s-SecretToken; the token is needed to open them.
    private static string SecretPart(string[] segments) =>
        segments.Length >= 3 && segments[2].StartsWith("s-", StringComparison.Ordinal) && segments[2].Length > 2 && segments[2][2..].All(char.IsAsciiLetterOrDigit)
            ? "/" + segments[2]
            : "";

    private static bool IsTrackPath(string[] segments) =>
        !_reservedFirstSegments.Contains(segments[0]) &&
        segments[1] is not ("sets" or "likes" or "tracks" or "albums" or "reposts" or "followers" or "following" or "popular-tracks") &&
        segments.Take(2).All(segment => segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
}
