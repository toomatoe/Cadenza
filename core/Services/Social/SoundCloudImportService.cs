using System.Text.RegularExpressions;
using System.Threading.Channels;
using Cadenza.Core.Exceptions;
using Cadenza.Core.Interfaces;
using Cadenza.Core.Models.Social;

namespace Cadenza.Core.Services.Social;

/// <summary>
/// Adds SoundCloud songs from pasted links: opens each page, watches the Downloads folder while links are
/// waiting, and uploads each music file that lands there, labelled with its link. The watcher exists only
/// for the length of one import.
/// </summary>
public sealed partial class SoundCloudImportService : ISoundCloudImportService
{
    private const int HeaderBytes = 16;
    private const int MinMatchLength = 4;
    private static readonly TimeSpan _settleDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan _settleLimit = TimeSpan.FromSeconds(60);

    private readonly ISharedLibraryService _library;
    private readonly Action<string> _recycleFile;

    /// <param name="library">Uploads the files.</param>
    /// <param name="recycleFile">Moves a file to the Recycle Bin (when the person asks for downloads to be removed).</param>
    public SoundCloudImportService(ISharedLibraryService library, Action<string> recycleFile)
    {
        _library = library;
        _recycleFile = recycleFile;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<SoundCloudImportItem>> ImportAsync(
        ISocialClient client,
        IReadOnlyList<string> links,
        SoundCloudImportOptions options,
        Action<string> openPage,
        IProgress<SoundCloudImportItem>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(openPage);
        var tidy = links.Select(SoundCloudLinks.Normalize).OfType<string>().Distinct().ToArray();
        if (tidy.Length == 0)
            throw new ArgumentException("Paste SoundCloud track links, like soundcloud.com/artist/track.", nameof(links));

        if (tidy.Length > ISoundCloudImportService.MaxLinks)
            throw new ArgumentException($"Add up to {ISoundCloudImportService.MaxLinks} links at a time.", nameof(links));

        var items = tidy.Select(link => new SoundCloudImportItem(link, SoundCloudImportState.Waiting)).ToArray();
        void Update(int index, SoundCloudImportItem item)
        {
            items[index] = item;
            progress?.Report(item);
        }

        var arrivals = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        using var watcher = new FileSystemWatcher(options.DownloadsFolder)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName,
        };

        // Browsers write to a temporary name and rename it when the download finishes; some create the final
        // name early, empty, so a file is only taken once it has content and is no longer being written.
        watcher.Created += (_, e) => arrivals.Writer.TryWrite(e.FullPath);
        watcher.Renamed += (_, e) => arrivals.Writer.TryWrite(e.FullPath);
        watcher.Error += (_, e) => arrivals.Writer.TryComplete(e.GetException());
        watcher.EnableRaisingEvents = true;

        foreach (var item in items)
        {
            progress?.Report(item);
            openPage(item.Link);
        }

        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (items.Any(item => item.State == SoundCloudImportState.Waiting))
        {
            if (await NextArrivalAsync(arrivals.Reader, options.IdleTimeout, cancellationToken) is not { } path)
                break;

            if (!MusicFormats.HasMusicExtension(path) || taken.Contains(path) || !await IsCompleteMusicAsync(path, cancellationToken))
                continue;

            taken.Add(path);
            var index = Match(items, Path.GetFileNameWithoutExtension(path));
            var fileName = Path.GetFileName(path);
            Update(index, items[index].With(SoundCloudImportState.Uploading, fileName));
            try
            {
                await _library.UploadSoundCloudFileAsync(client, path, items[index].Link, cancellationToken);
            }
            catch (SocialException error) when (!error.IsSignedOut)
            {
                Update(index, items[index].With(SoundCloudImportState.Failed, detail: error.Message));
                continue;
            }

            Update(index, items[index].With(SoundCloudImportState.Added, detail: options.RemoveAfterAdding ? Recycle(path) : ""));
        }

        for (var i = 0; i < items.Length; i++)
        {
            if (items[i].State == SoundCloudImportState.Waiting)
                Update(i, items[i].With(SoundCloudImportState.NoDownload, detail: "No download arrived. This track may not offer downloads."));
        }

        return items;
    }

    /// <summary>
    /// The waiting link a downloaded file belongs to: the first whose track name (from the link) and the file
    /// name contain one another once punctuation is ignored, or else the first waiting link.
    /// </summary>
    /// <returns>The index into <paramref name="items"/>; at least one item must be waiting.</returns>
    public static int Match(IReadOnlyList<SoundCloudImportItem> items, string fileName)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(fileName);
        var file = Key(CopySuffix().Replace(fileName, ""));
        var first = -1;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].State != SoundCloudImportState.Waiting)
                continue;

            if (first < 0)
                first = i;

            var slug = Key(SoundCloudLinks.Slug(items[i].Link));
            if (slug.Length >= MinMatchLength && file.Length >= MinMatchLength && (file.Contains(slug, StringComparison.Ordinal) || slug.Contains(file, StringComparison.Ordinal)))
                return i;
        }

        return first >= 0 ? first : throw new InvalidOperationException("No link is waiting for a download.");
    }

    private static string Key(string value) => new([.. value.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    private static async Task<string?> NextArrivalAsync(ChannelReader<string> reader, TimeSpan idleTimeout, CancellationToken cancellationToken)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        idle.CancelAfter(idleTimeout);
        try
        {
            return await reader.ReadAsync(idle.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (ChannelClosedException)
        {
            // The watcher failed (for example, the folder was removed); treat the rest as not arriving.
            return null;
        }
    }

    /// <summary>Waits until the file can be opened exclusively, then checks it has music content. Short-lived: only while a download finishes.</summary>
    private static async Task<bool> IsCompleteMusicAsync(string path, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + _settleLimit;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                if (stream.Length == 0)
                    return false;

                var header = new byte[HeaderBytes];
                var read = await stream.ReadAtLeastAsync(header, HeaderBytes, throwOnEndOfStream: false, cancellationToken);

                return MusicFormats.Detect(header.AsSpan(0, read)) is not null;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (IOException)
            {
                // Still being written; try again shortly.
                await Task.Delay(_settleDelay, cancellationToken);
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        return false;
    }

    private string Recycle(string path)
    {
        try
        {
            _recycleFile(path);

            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return "Added, but the download couldn't be moved to the Recycle Bin.";
        }
    }

    // Windows names a second download of the same file "name (1).mp3".
    [GeneratedRegex(@"\s*\(\d+\)$")]
    private static partial Regex CopySuffix();
}
