using Cadenza.Core.Exceptions;
using Cadenza.Core.Interfaces;
using Cadenza.Core.Models;
using Cadenza.Core.Models.Social;
using Cadenza.Core.Services.Music;

namespace Cadenza.Core.Services.Social;

/// <summary>
/// The shared library: uploads (tags read on this PC), folder imports, search results as tracks, and
/// playable files from a bounded cache. Holds no connection of its own; the Friends client is passed in.
/// </summary>
public sealed class SharedLibraryService : ISharedLibraryService
{
    /// <summary>Most files one folder import picks up.</summary>
    public const int MaxImportFiles = 2000;

    private const string DefaultFormat = "mp3";
    private const int TooManyRequests = 429;

    // Library ID → file format, learned from search and uploads; only names the cached file.
    private readonly Dictionary<string, string> _formats = [];
    private readonly LibraryCache _cache;

    /// <param name="cacheFolder">Where downloaded songs are kept (capped at <see cref="LibraryCache.DefaultMaxBytes"/>).</param>
    public SharedLibraryService(string cacheFolder)
    {
        _cache = new LibraryCache(cacheFolder);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Track>> SearchAsync(ISocialClient client, string query, CancellationToken cancellationToken)
    {
        var found = await client.SearchMusicAsync(query, cancellationToken);

        return ToTracks(found);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Track>> GetSoundCloudAsync(ISocialClient client, int offset, CancellationToken cancellationToken)
    {
        var songs = await client.GetSoundCloudAsync(offset, cancellationToken);

        // Older Friends servers ignore the filter and return the newest mixed page.
        return ToTracks(songs.Where(song => song.Origin == MusicOrigin.SoundCloud).ToArray());
    }

    private Track[] ToTracks(IReadOnlyList<LibraryTrack> found)
    {
        foreach (var song in found)
            _formats[song.Id] = song.Format;

        return found.Select(song => song.ToTrack()).ToArray();
    }

    /// <inheritdoc/>
    public Task<string> GetPlayableFileAsync(ISocialClient client, Track track, CancellationToken cancellationToken) =>
        _cache.GetAsync(client, track.Id, _formats.GetValueOrDefault(track.Id, DefaultFormat), cancellationToken);

    /// <inheritdoc/>
    public async Task<UploadSummary> UploadAsync(
        ISocialClient client,
        IReadOnlyList<string> paths,
        MusicOrigin origin,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var added = 0;
        var skipped = new List<string>();
        for (var i = 0; i < paths.Count; i++)
        {
            var name = Path.GetFileName(paths[i]);
            progress?.Report(skipped.Count == 0
                ? $"Adding {i + 1} of {paths.Count}: {name}…"
                : $"Adding {i + 1} of {paths.Count}: {name}… ({skipped.Count} skipped)");
            if (ReadMusic(paths[i]) is not { } metadata)
            {
                skipped.Add($"{name} (not an {MusicFormats.SupportedNames} file)");
                continue;
            }

            // A SoundCloud link in the file's tags wins over the batch's origin.
            if (origin == MusicOrigin.SoundCloud && metadata.Origin != MusicOrigin.SoundCloud)
                metadata = metadata.WithOrigin(MusicOrigin.SoundCloud, "");

            try
            {
                Remember(await client.UploadMusicAsync(paths[i], metadata, cancellationToken));
                added++;
            }
            catch (SocialException error) when (error.StatusCode == TooManyRequests)
            {
                return new UploadSummary(added, skipped, paths.Count - i);
            }
            catch (SocialException error) when (!error.IsSignedOut)
            {
                skipped.Add($"{name} ({error.Message})");
            }
        }

        return new UploadSummary(added, skipped);
    }

    /// <inheritdoc/>
    public Task<UploadSummary> ImportFolderAsync(
        ISocialClient client,
        string folder,
        MusicOrigin origin,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        return UploadAsync(client, FindMusicFiles(folder), origin, progress, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<LibraryTrack> UploadSoundCloudFileAsync(ISocialClient client, string path, string link, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        var tidy = SoundCloudLinks.Normalize(link) ?? throw new ArgumentException("That isn't a SoundCloud track link.", nameof(link));
        var metadata = ReadMusic(path) ?? throw new SocialException(415, $"{Path.GetFileName(path)} isn't an {MusicFormats.SupportedNames} file.");
        var song = await client.UploadMusicAsync(path, metadata.WithOrigin(MusicOrigin.SoundCloud, tidy), cancellationToken);
        Remember(song);

        return song;
    }

    /// <summary>
    /// Music files (by extension) in <paramref name="folder"/> and its immediate subfolders, sorted by path and
    /// capped at <see cref="MaxImportFiles"/>. Folders that can't be read are passed over.
    /// </summary>
    public static IReadOnlyList<string> FindMusicFiles(string folder)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 1 };

        return Directory.EnumerateFiles(folder, "*", options)
            .Where(MusicFormats.HasMusicExtension)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Take(MaxImportFiles)
            .ToArray();
    }

    /// <inheritdoc/>
    public void ClearCache() => _cache.Clear();

    private static UploadMetadata? ReadMusic(string path)
    {
        try
        {
            return MusicFileReader.Read(path)?.Metadata;
        }
        catch (IOException)
        {
            // Deleted, locked or unreadable since it was chosen: reported as not music.
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
            return null;
        }
    }

    private void Remember(LibraryTrack song) => _formats[song.Id] = song.Format;
}
