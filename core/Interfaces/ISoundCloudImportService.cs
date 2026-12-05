using Cadenza.Core.Models.Social;

namespace Cadenza.Core.Interfaces;

/// <summary>
/// Adds SoundCloud songs to the shared library from pasted track links: opens each track's page, then
/// uploads the files the person downloads with SoundCloud's own Download button as they land in the
/// Downloads folder. Cadenza never fetches audio from SoundCloud itself.
/// </summary>
public interface ISoundCloudImportService
{
    /// <summary>Most links one import takes.</summary>
    const int MaxLinks = 50;

    /// <summary>
    /// Watches <see cref="SoundCloudImportOptions.DownloadsFolder"/> (events only, no polling), calls
    /// <paramref name="openPage"/> for each link, and uploads each new music file, matched to a link by its
    /// name or else by order. Stops once every link is settled or nothing arrives for the idle timeout.
    /// </summary>
    /// <param name="links">SoundCloud track links; invalid ones and duplicates are dropped.</param>
    /// <param name="openPage">Opens a link in the browser.</param>
    /// <param name="progress">Receives each link's state as it changes.</param>
    /// <returns>Every link's final state.</returns>
    /// <exception cref="ArgumentException">None of the links is a SoundCloud track link, or there are more than <see cref="MaxLinks"/>.</exception>
    /// <exception cref="Exceptions.SocialException">The Friends sign-in ended.</exception>
    Task<IReadOnlyList<SoundCloudImportItem>> ImportAsync(
        ISocialClient client,
        IReadOnlyList<string> links,
        SoundCloudImportOptions options,
        Action<string> openPage,
        IProgress<SoundCloudImportItem>? progress,
        CancellationToken cancellationToken);
}
