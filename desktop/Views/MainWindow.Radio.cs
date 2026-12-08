using Cadenza.Core.Models;
using Microsoft.UI.Xaml;

namespace Cadenza.Desktop.Views;

/// <summary>
/// Similar-artist radio: when the list a song was played from runs out (or the song was played on its own, from
/// For you or Friends), playback carries on with songs by artists like the last one. The next run is fetched
/// while the last song plays, so there is no gap; nothing is fetched unless a list is about to run out.
/// </summary>
public sealed partial class MainWindow
{
    private const string RadioPrefix = "Radio · ";
    private const string StartingRadioLabel = "Starting radio…";
    private const int RadioLoadAttempts = 3;
    private static readonly TimeSpan _radioWait = TimeSpan.FromSeconds(15);

    private Task<IReadOnlyList<Track>>? _radio;
    private Track? _radioSeed;
    private CancellationTokenSource? _radioFetch;
    private bool _radioWaiting;

    private bool RadioAvailable => _preferences.AutoplayRadio && _auth.IsConnected && !_closing;

    /// <summary>Starts fetching radio for the current song when nothing is queued after it. Cheap to call often.</summary>
    private void PrefetchRadioIfNeeded()
    {
        // A null context means only queue entries were played; radio carries on after those too.
        if (!RadioAvailable || _navigator.Current is not { } seed || _queue.Entries.Count > 0 || _navigator.Context is { HasNext: true })
            return;

        if (ReferenceEquals(_radioSeed, seed) || string.IsNullOrWhiteSpace(seed.LeadArtist))
            return;

        CancelRadio();
        _radioSeed = seed;
        _radioFetch = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _radio = FetchRadioAsync(seed, _radioFetch.Token);
    }

    private async Task<IReadOnlyList<Track>> FetchRadioAsync(Track seed, CancellationToken cancellationToken)
    {
        // Don't repeat the list that just ran out, or anything played recently.
        var exclude = _navigator.History.Select(track => track.Id)
            .Concat(_navigator.Context?.Tracks.Select(track => track.Id) ?? [])
            .Append(seed.Id)
            .ToHashSet(StringComparer.Ordinal);

        try
        {
            return await _services.Recommendations.RadioAsync(seed, _preferences.Discovery, exclude, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Fetched in the background and often never awaited, so failures end here rather than going unobserved.
            App.Log.Warn($"Radio after {seed.LeadArtist} failed: {error.GetType().Name}: {error.Message}");
            return [];
        }
    }

    /// <summary>
    /// Plays the next queue entry or list song, else radio. The radio wait happens outside
    /// <see cref="PlaybackWorkAsync"/>, so the player stays usable while it arrives; a song the user picks meanwhile wins.
    /// </summary>
    /// <param name="userAsked">Next was pressed: say so when nothing is left. A track ending on its own stays quiet.</param>
    private async Task AdvanceOrRadioAsync(bool userAsked)
    {
        var advanced = true;
        await PlaybackWorkAsync(async ct => advanced = await AdvanceAsync(ct));
        var current = _navigator.Current;
        if (advanced || _closing || await ContinueWithRadioAsync() || !userAsked || !ReferenceEquals(_navigator.Current, current))
            return;

        Message(_navigator.Context is { } context ? EndOfListMessage(context.Name)
            : _navigator.Current is not null ? EndOfListMessage("your queue")
            : "Choose a track or add one to your queue.");
    }

    /// <summary>Waits for the radio fetched for the current song, then plays it.</summary>
    /// <returns><see langword="true"/> when radio started, or is already being waited for.</returns>
    private async Task<bool> ContinueWithRadioAsync()
    {
        if (_radioWaiting)
            return true;

        if (!RadioAvailable || _navigator.Current is not { } seed)
            return false;

        PrefetchRadioIfNeeded();
        if (_radio is not { } pending || !ReferenceEquals(_radioSeed, seed))
            return false;

        var label = PlaybackLabel.Text;
        _radioWaiting = true;
        PlaybackLabel.Text = StartingRadioLabel;
        try
        {
            var tracks = await WaitForRadioAsync(seed, pending);

            // The user picked something else, or radio was switched off, while this waited.
            if (tracks.Count == 0 || !ReferenceEquals(_navigator.Current, seed) || !ReferenceEquals(_radio, pending))
                return false;

            var played = false;
            await PlaybackWorkAsync(async ct => played = await PlayRadioAsync(seed, tracks, ct));
            if (played)
                _radio = null;

            return played;
        }
        finally
        {
            _radioWaiting = false;
            if (!_closing && PlaybackLabel.Text == StartingRadioLabel)
                PlaybackLabel.Text = label;
        }
    }

    private async Task<IReadOnlyList<Track>> WaitForRadioAsync(Track seed, Task<IReadOnlyList<Track>> pending)
    {
        try
        {
            return await pending.WaitAsync(_radioWait, _lifetime.Token);
        }
        catch (TimeoutException)
        {
            App.Log.Warn($"Radio after {seed.LeadArtist} took longer than {_radioWait.TotalSeconds} s");
        }
        catch (OperationCanceledException)
        {
            // Closing, or radio was switched off or replaced.
        }

        return [];
    }

    /// <summary>Plays radio from its first song that loads; a song that won't load is stepped over, as in a list.</summary>
    private async Task<bool> PlayRadioAsync(Track seed, IReadOnlyList<Track> tracks, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(_navigator.Current, seed))
            return false;

        var name = RadioPrefix + seed.LeadArtist;
        var attempts = Math.Min(tracks.Count, RadioLoadAttempts);
        for (var index = 0; ; index++)
        {
            try
            {
                await PlayFromAsync(new PlaybackContext(name, tracks, index), cancellationToken);
                return true;
            }
            catch (Exception error) when (error is not OperationCanceledException && index < attempts - 1)
            {
                App.Log.Warn($"Radio song {tracks[index].Id} didn't load: {error.GetType().Name}: {error.Message}");
            }
        }
    }

    private void CancelRadio()
    {
        _radioFetch?.Cancel();
        _radioFetch?.Dispose();
        _radioFetch = null;
        _radio = null;
        _radioSeed = null;
    }

    private void AutoplayRadio_Toggled(object sender, RoutedEventArgs e)
    {
        if (_preferences.AutoplayRadio == AutoplayRadioSwitch.IsOn)
            return;

        _preferences = _preferences with { AutoplayRadio = AutoplayRadioSwitch.IsOn };
        _services.Preferences.Save(_preferences);
        if (!AutoplayRadioSwitch.IsOn)
            CancelRadio();
        else
            PrefetchRadioIfNeeded();
    }

    /// <summary>What Next says when the list is over and radio couldn't carry on.</summary>
    private string EndOfListMessage(string listName) =>
        RadioAvailable
            ? $"That's the end of {listName}, and no similar songs were found. Add songs to your queue to keep listening."
            : $"That's the end of {listName}. Add songs to your queue to keep listening.";
}
