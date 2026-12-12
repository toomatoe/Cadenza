using System.Collections.ObjectModel;
using Cadenza.Core.Exceptions;
using Cadenza.Core.Interfaces;
using Cadenza.Core.Models;
using Cadenza.Core.Models.Social;
using Cadenza.Core.Services.Social;
using Cadenza.Desktop.Models;
using Cadenza.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace Cadenza.Desktop.Views;

/// <summary>
/// The shared Cadenza library in the window: adding songs (files, folders, SoundCloud downloads), library
/// results in search, and playing library songs. The work itself is in <see cref="ISharedLibraryService"/>
/// and <see cref="ISoundCloudImportService"/>.
/// </summary>
public sealed partial class MainWindow
{
    private const string JoinFirst = "Join Cadenza Friends first (Friends page). Songs you add go to your group's shared library.";
    private const string SignInEnded = "Your Cadenza Friends sign-in ended. Join again with a new invite.";
    private const string SoundCloudTag = "SoundCloud";
    private const int MaxSkippedShown = 5;
    private static readonly TimeSpan _soundCloudIdleTimeout = TimeSpan.FromMinutes(10);

    // The running import (files, folder or SoundCloud links), or null.
    private CancellationTokenSource? _import;

    /// <summary>The pasted SoundCloud links and their progress, shown in the import panel.</summary>
    public ObservableCollection<SoundCloudImportItem> ImportLinks { get; } = [];

    private async Task PlayLibraryTrackAsync(Track track, CancellationToken cancellationToken)
    {
        if (FriendsPage.Client is not { } social)
            throw new InvalidOperationException("Join Cadenza Friends to play songs from the shared library.");

        PlaybackLabel.Text = "Downloading…";
        string path;
        try
        {
            path = await _services.SharedLibrary.GetPlayableFileAsync(social, track, cancellationToken);
        }
        catch (SocialException error)
        {
            throw new InvalidOperationException(error.Message, error);
        }

        var engine = EnsureEngine();
        await engine.SetVolumeAsync((uint)VolumeSlider.Value, cancellationToken);
        uint stamp;
        _awaitingTrackLoad = true;
        try
        {
            stamp = await engine.LoadFileAsync(path, cancellationToken);
        }
        finally
        {
            _awaitingTrackLoad = false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        _playingFile = true;
        ShowLoadedTrack(engine, track, stamp);
    }

    /// <summary>Adds matching library songs to the top of Spotify search results. Silent when offline.</summary>
    private async Task AddLibraryResultsAsync(string query, CancellationToken cancellationToken)
    {
        if (FriendsPage.Client is not { } social)
            return;

        IReadOnlyList<Track> found;
        try
        {
            found = await _services.SharedLibrary.SearchAsync(social, query, cancellationToken);
        }
        catch (SocialException)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        for (var i = found.Count - 1; i >= 0; i--)
            Tracks.Insert(0, found[i]);

        UpdateEmpty();
    }

    private async Task LoadSoundCloudAsync(CancellationToken cancellationToken)
    {
        _hasMore = false;
        MoreButton.Visibility = Visibility.Collapsed;
        if (FriendsPage.Client is not { } social)
        {
            SoundCloudStatus.Text = JoinFirst;
            return;
        }

        SoundCloudStatus.Text = "Loading SoundCloud songs…";
        try
        {
            var page = await _services.SharedLibrary.GetSoundCloudAsync(social, Tracks.Count, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var ids = Tracks.Select(track => track.Id).ToHashSet();
            var before = Tracks.Count;
            foreach (var track in page)
                if (ids.Add(track.Id))
                    Tracks.Add(track);

            _hasMore = page.Count == SocialRules.PageSize && Tracks.Count > before;
            MoreButton.Visibility = ToVisibility(_hasMore);
            SoundCloudStatus.Text = Tracks.Count == 0 ? "No SoundCloud songs yet." : $"Shared tracks · {Tracks.Count}";
            UpdateQueueControls();
        }
        catch (SocialException error)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (error.IsSignedOut)
                FriendsPage.Forget();
            SoundCloudStatus.Text = error.IsSignedOut ? SignInEnded : error.Message;
        }
    }

    // ── Adding songs ──

    private async void UploadMusic_Click(object sender, RoutedEventArgs e)
    {
        if (FriendsPage.Client is not { } social)
        {
            Message(JoinFirst);
            return;
        }

        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
        foreach (var extension in MusicFormats.Extensions)
            picker.FileTypeFilter.Add(extension);

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var files = await picker.PickMultipleFilesAsync();
        if (files.Count == 0)
            return;

        var paths = files.Select(file => file.Path).ToArray();
        await RunUploadAsync("Adding songs", (progress, token) => _services.SharedLibrary.UploadAsync(social, paths, MusicOrigin.Upload, progress, token));
    }

    private async void ImportFolder_Click(object sender, RoutedEventArgs e)
    {
        if (FriendsPage.Client is not { } social)
        {
            Message(JoinFirst);
            return;
        }

        var origin = (sender as FrameworkElement)?.Tag as string == SoundCloudTag ? MusicOrigin.SoundCloud : MusicOrigin.Upload;
        var picker = new FolderPicker
        {
            SuggestedStartLocation = origin == MusicOrigin.SoundCloud ? PickerLocationId.Downloads : PickerLocationId.MusicLibrary,
        };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        if (await picker.PickSingleFolderAsync() is not { } folder)
            return;

        var title = origin == MusicOrigin.SoundCloud ? "Adding SoundCloud downloads" : $"Importing {folder.Name}";
        await RunUploadAsync(title, (progress, token) => _services.SharedLibrary.ImportFolderAsync(social, folder.Path, origin, progress, token));
    }

    private async void AddFromSoundCloud_Click(object sender, RoutedEventArgs e)
    {
        if (FriendsPage.Client is not { } social)
        {
            Message(JoinFirst);
            return;
        }

        var linkBox = new TextBox
        {
            Header = "SoundCloud track links, one per line",
            PlaceholderText = "https://soundcloud.com/artist/track",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 160,
        };
        AutomationProperties.SetName(linkBox, "SoundCloud track links");
        var removeBox = new CheckBox { Content = "Move the downloads to the Recycle Bin after adding them" };
        var help = new TextBlock
        {
            Text = "Cadenza opens each track's page. Click SoundCloud's Download button on each one, and Cadenza adds the file " +
                "from your Downloads folder by itself. Only tracks whose artist offers a download can be added.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = AppearanceBrush("MutedText"),
        };
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Add from SoundCloud",
            Content = new StackPanel { Spacing = 12, Children = { help, linkBox, removeBox } },
            PrimaryButtonText = "Open pages",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            return;

        var lines = linkBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var links = lines.Select(SoundCloudLinks.Normalize).OfType<string>().Distinct().ToArray();
        if (links.Length == 0)
        {
            Message("Those don't look like SoundCloud track links. Paste links like soundcloud.com/artist/track.", InfoBarSeverity.Warning);
            return;
        }

        if (links.Length > ISoundCloudImportService.MaxLinks)
        {
            Message($"Add up to {ISoundCloudImportService.MaxLinks} links at a time.", InfoBarSeverity.Warning);
            return;
        }

        if (BeginImport("Adding from SoundCloud") is not { } import)
            return;

        foreach (var link in links)
            ImportLinks.Add(new SoundCloudImportItem(link, SoundCloudImportState.Waiting));

        var ignored = lines.Length - lines.Count(line => SoundCloudLinks.Normalize(line) is not null);
        ImportStatus.Text = "Click Download on each SoundCloud page. Cadenza adds each file as it lands in Downloads." +
            (ignored > 0 ? $" {ignored} line(s) weren't SoundCloud track links and were left out." : "");
        var progress = new Progress<SoundCloudImportItem>(ShowImportItem);
        try
        {
            var options = new SoundCloudImportOptions(WindowsFiles.DownloadsFolder(), removeBox.IsChecked == true, _soundCloudIdleTimeout);
            var results = await _services.SoundCloudImport.ImportAsync(social, links, options, OpenInBrowser, progress, import.Token);
            var added = results.Count(item => item.State == SoundCloudImportState.Added);
            ImportStatus.Text = $"Added {added} of {results.Count}. Anyone on your server can now find them in search.";
            Message(ImportStatus.Text, added == results.Count ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (SocialException error) when (error.IsSignedOut)
        {
            FriendsPage.Forget();
            Message(SignInEnded, InfoBarSeverity.Warning);
        }
        catch (ArgumentException)
        {
            // The watcher can't watch a folder that isn't there.
            Message("Cadenza couldn't find your Downloads folder, so it can't pick up SoundCloud downloads.", InfoBarSeverity.Warning);
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            ImportStatus.Text = "Stopped. Songs added so far stay in the library.";
        }
        catch (OperationCanceledException)
        {
            // The window is closing.
        }
        finally
        {
            await EndImportAsync(keepPanel: true);
        }
    }

    private void StopImport_Click(object sender, RoutedEventArgs e)
    {
        if (_import is { } import)
            import.Cancel();
        else
            ImportPanel.Visibility = Visibility.Collapsed;
    }

    /// <summary>Runs a file or folder upload with the import panel showing progress, then reports the outcome.</summary>
    private async Task RunUploadAsync(string title, Func<IProgress<string>, CancellationToken, Task<UploadSummary>> upload)
    {
        if (BeginImport(title) is not { } import)
            return;

        try
        {
            var progress = new Progress<string>(text => ImportStatus.Text = text);
            ReportUpload(await upload(progress, import.Token));
        }
        catch (SocialException error) when (error.IsSignedOut)
        {
            FriendsPage.Forget();
            Message(SignInEnded, InfoBarSeverity.Warning);
        }
        catch (SocialException error)
        {
            Message(error.Message, InfoBarSeverity.Warning);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Message("Cadenza couldn't read that folder.", InfoBarSeverity.Warning);
        }
        catch (OperationCanceledException) when (!_lifetime.IsCancellationRequested)
        {
            Message("Stopped adding songs. Songs added so far stay in the library.");
        }
        catch (OperationCanceledException)
        {
            // The window is closing.
        }
        finally
        {
            await EndImportAsync(keepPanel: false);
        }
    }

    /// <returns>The import's cancellation source, or null when another import is still running.</returns>
    private CancellationTokenSource? BeginImport(string title)
    {
        if (_import is not null)
        {
            Message("Songs are still being added. Stop that first, or wait for it to finish.");
            return null;
        }

        _import = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        ImportLinks.Clear();
        ImportTitle.Text = title;
        ImportStatus.Text = "";
        SetImportButton(running: true);
        ImportPanel.Visibility = Visibility.Visible;
        AddSongsButton.IsEnabled = false;

        return _import;
    }

    private async Task EndImportAsync(bool keepPanel)
    {
        _import?.Dispose();
        _import = null;
        if (_closing)
            return;

        AddSongsButton.IsEnabled = true;
        SetImportButton(running: false);
        if (!keepPanel)
            ImportPanel.Visibility = Visibility.Collapsed;

        if (_view == AppView.SoundCloud)
            await NavigateAsync(AppView.SoundCloud);
    }

    private void SetImportButton(bool running)
    {
        ImportStopLabel.Text = running ? "Stop" : "Close";
        AutomationProperties.SetName(ImportStopButton, running ? "Stop adding songs" : "Close the import summary");
    }

    private void ShowImportItem(SoundCloudImportItem item)
    {
        for (var i = 0; i < ImportLinks.Count; i++)
        {
            if (ImportLinks[i].Link == item.Link)
            {
                ImportLinks[i] = item;
                break;
            }
        }

        var settled = ImportLinks.Count(link => link.State is not (SoundCloudImportState.Waiting or SoundCloudImportState.Uploading));
        if (settled > 0)
            ImportStatus.Text = $"{settled} of {ImportLinks.Count} done. Click Download on the remaining pages; Cadenza is watching your Downloads folder.";
    }

    private void ReportUpload(UploadSummary summary)
    {
        var added = summary.Added == 1 ? "Added 1 song to the shared library." : $"Added {summary.Added} songs to the shared library.";
        if (summary.NotTried > 0)
        {
            Message($"{added} The server's hourly upload limit was reached, so {summary.NotTried} file(s) weren't tried. " +
                "Add them again later; songs already in the library are recognised and skipped.", InfoBarSeverity.Warning);
            return;
        }

        if (summary.Skipped.Count == 0)
        {
            Message(added + " Anyone on your server can now find them in search.", InfoBarSeverity.Success);
            return;
        }

        var shown = string.Join("; ", summary.Skipped.Take(MaxSkippedShown));
        var more = summary.Skipped.Count > MaxSkippedShown ? $"; and {summary.Skipped.Count - MaxSkippedShown} more" : "";
        Message($"{added} Skipped: {shown}{more}", InfoBarSeverity.Warning);
    }

    private void OpenTrackPage(Track track)
    {
        if (track.HasPage)
            OpenInBrowser(track.Url);
        else if (track.IsSoundCloud)
            Message("This SoundCloud song was added without its link, so there's no page to open.");
        else
            Message("This song is from the Cadenza library, so it has no Spotify page.");
    }

    /// <summary>The engine can take commands: signed in to Spotify, or playing a library file.</summary>
    private bool EngineReady => _engine is not null && (_nativeConnected || _playingFile);
}
