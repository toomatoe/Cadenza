# Playback controls, Liked songs and scores

## Player bar

Shuffle, Previous, Play/Pause, Next. Play and pause are one button, as in Spotify; there is no
separate Stop. The hero card's Play button on the library page toggles the same playback.

## What Next and Previous play

`PlaybackNavigator` (core) owns the order:

- Starting a track from a list (library cards, Liked songs, a playlist, search results) makes
  that list the **play context** (`PlaybackContext`, a copy capped at 500 tracks). Changing
  the page afterwards doesn't move playback.
- **Next** plays the listening queue first (each entry is consumed once it loads), then
  carries on through the context after the track it was on, then into radio (below). When a
  track ends on its own it carries on the same way, quietly.
- **Previous** restarts the track after 3 seconds in. Before that it goes back through the
  tracks played this session (up to 50), stepping the context back too, so Next afterwards
  plays the right track.
- State changes only after a track has loaded, so a failed load leaves the order as it was.

## Radio when a list runs out

A song played on its own (For you, Friends) is a one-song context, so it "runs out" at once.
When nothing is queued and the context has no next song, Cadenza fetches **similar-artist
radio** while the last song plays (`MainWindow.Radio.cs`, `RecommendationService.RadioAsync`,
`RecommendationEngine.RadioAsync`), so the next song starts without a gap:

- Seeds: the playing song's lead artist, plus your two top artists at 0.3 weight, so radio
  leans a little toward your taste.
- Candidates: up to 12 ListenBrainz-similar artists and the seed artist, at most 2 songs each,
  20 songs a run, ordered by the For you scoring and the Discovery dial.
- Unlike For you, songs you already saved are allowed. The list that just ran out, the last 50
  songs played and anything marked "not interested" are left out.
- The run plays as a context named "Radio · Artist". When its last song plays, the next run
  is fetched from that song, so radio keeps going.
- The player stays usable while radio arrives; a song you pick meanwhile wins. A radio song
  that won't load is stepped over (up to 3). If the fetch fails or takes over 15 seconds,
  playback stops and Next says so. Fetch failures are logged, never shown as errors. If your
  taste profile can't be loaded, the seed artist steers alone.
- Radio also follows a queue that runs out with no list behind it.
- It needs Spotify (searches resolve the songs). **Settings > Queue preferences > When a list
  ends** turns it off; it's on by default. The taste profile behind it is rebuilt at most every
  30 minutes, since building one costs a dozen Spotify calls.

## Liked songs

The heart in the player saves the playing song to Liked songs: a list kept on this device in
`%LOCALAPPDATA%\Cadenza\liked-and-scored-songs.json` (`PersonalSongsStore`). It holds the
track's details, so Spotify and shared-library songs both work and the list shows without a
Spotify request. Likes survive restarts and disconnecting Spotify. They are not written back
to Spotify's own Liked Songs, which would need a new Spotify permission.

- The **Liked songs** card on the library page opens the list as a playlist page you can play from.
- The **Liked** chip shows the same list on the library page.

## Scores

The button next to the heart lets you give the playing song an optional score from 1 to 10,
or clear it. Cadenza never asks for a score and nothing waits on one. Scores are stored with
likes, on this device only.

## Keeping the UI thread free

Likes, scores, listening history and the recommendation track cache are changed in memory
and written to disk on a background task. Bursts are merged into one write in flight and at
most one queued behind it, so a song ending never waits on the disk.
