using Cadenza.Core.Models;
using Cadenza.Core.Models.Social;

namespace Cadenza.Core.Interfaces;

/// <summary>The shared Cadenza library on the Friends server: adding songs, finding them, and getting a file to play.</summary>
public interface ISharedLibraryService
{
    /// <summary>Library songs matching <paramref name="query"/>, as tracks for the search list.</summary>
    Task<IReadOnlyList<Track>> SearchAsync(ISocialClient client, string query, CancellationToken cancellationToken);

    /// <summary>Loads one page of playable SoundCloud downloads.</summary>
    Task<IReadOnlyList<Track>> GetSoundCloudAsync(ISocialClient client, int offset, CancellationToken cancellationToken);

    /// <summary>A local file for a library track, downloading it into the bounded cache first if needed.</summary>
    Task<string> GetPlayableFileAsync(ISocialClient client, Track track, CancellationToken cancellationToken);

    /// <summary>
    /// Reads each file's tags and uploads it, one at a time. Files that aren't supported music, or that the server
    /// refuses, are skipped. When the server's hourly limit is reached, the rest are left for later (<see cref="UploadSummary.NotTried"/>).
    /// </summary>
    /// <param name="origin">Labels the batch; a SoundCloud link in a file's tags marks that song as SoundCloud either way.</param>
    /// <param name="progress">Receives "Adding 2 of 5: name…" messages.</param>
    /// <exception cref="Exceptions.SocialException">The sign-in ended (other server errors only skip that file).</exception>
    Task<UploadSummary> UploadAsync(
        ISocialClient client,
        IReadOnlyList<string> paths,
        MusicOrigin origin,
        IProgress<string>? progress,
        CancellationToken cancellationToken);

    /// <summary>
    /// Uploads the music files in a folder and its immediate subfolders (up to 2,000). Songs already in the library
    /// are recognised by the server, so importing the same folder again adds only new files.
    /// </summary>
    /// <exception cref="Exceptions.SocialException">The sign-in ended.</exception>
    Task<UploadSummary> ImportFolderAsync(
        ISocialClient client,
        string folder,
        MusicOrigin origin,
        IProgress<string>? progress,
        CancellationToken cancellationToken);

    /// <summary>Uploads one file downloaded from SoundCloud, labelled with its track link.</summary>
    /// <exception cref="Exceptions.SocialException">The file isn't supported music, or the server refused it.</exception>
    Task<LibraryTrack> UploadSoundCloudFileAsync(ISocialClient client, string path, string link, CancellationToken cancellationToken);

    /// <summary>Deletes downloaded songs (when leaving Friends).</summary>
    void ClearCache();
}
