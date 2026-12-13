# Cadenza

Cadenza is a personal music app for Windows, built with C#/WinUI 3 and Rust. Browse your Spotify library, make a queue, and shuffle with a little space between tracks by the same artist. The interface runs as a native Windows app.

## Download and try it

Visit [GitHub Releases](https://github.com/toomatoe/Cadenza/releases) and download **Cadenza-Setup.exe**. Run it, finish the setup wizard, then open **Cadenza** from your Start menu. Setup keeps the runtime files together, adds a shortcut, and includes an uninstaller. You don't need .NET, Rust, or VS Code installed.

If you prefer a portable copy, choose **Cadenza-windows-x64.zip**, use **Extract All**, then run **Cadenza.Desktop.exe** from the extracted folder. Keep its accompanying files together. GitHub's **Source code** downloads are for building the project yourself.

The download targets Windows 10 build 19041+ and Windows 11 on x64-compatible machines. Builds that aren't code-signed yet may make Windows warn about an unknown publisher; choose **More info**, then **Run anyway**. Native playback is experimental. Connecting Spotify needs no developer setup, but while Cadenza is in Spotify's development mode your account must be on its tester list; see [Connect your account](#connect-your-account).

## Updating

In a build containing the updater, open **Settings → Updates → Check for updates**, then
choose **Download and install**. The app verifies the installer and opens the setup wizard.
Preview releases are optional. Settings and sign-ins are kept; the session queue is not.
Existing older builds need this updater-enabled release installed once. See
[update behavior and release requirements](docs/features/updates.md).

## What works so far

Here's what's in the app:

- Native desktop navigation with Acrylic, Mica, and Solid backgrounds, restrained surface fills, artwork cards for the library and playlists, playlist cover headers, and a content-sized playback dock.
- Spotify Authorization Code with PKCE using the system browser and a temporary loopback callback listener.
- Windows Credential Manager token storage, serialized refresh, and disconnect cleanup.
- Asynchronous Spotify requests with paging, canceled stale searches, bounded retries, and rate-limit handling.
- In-memory queue editing, undo, and an explicit artist-spacing shuffle rule.
- Rust DLL boundary with bounded queues, request IDs, completion events, shutdown, and cross-language tests.
- Experimental librespot 0.8 session and Windows Rodio audio output, with native player events, play/pause, seek, volume, stop, and queue progression.
- Windows build/package workflow and PowerShell build script.

**Native playback is experimental and not yet verified with a live account.** The Windows build includes librespot; the default Rust build remains a bridge-only build. Player events drive status rather than command acceptance. Compilation and mocked API tests do not verify live sign-in, audible streaming, or lower memory usage. A Web API app's token may be rejected by Spotify's internal playback services; a successful metadata login does not guarantee streaming access.

## Build on Windows

Prerequisites: Windows 10 build 19041 or newer (Windows 11 recommended), .NET 10 SDK, Rust stable with the MSVC toolchain, and Visual Studio Build Tools with Desktop development with C++ plus a Windows SDK. Windows PowerShell 5.1 or PowerShell 7 works. Reopen PowerShell after installing prerequisites and confirm `dotnet --version` and `cargo --version` work.

```powershell
git clone https://github.com/toomatoe/Cadenza.git
cd Cadenza
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Publish
& .\artifacts\windows-x64\Cadenza.Desktop.exe
```

To build and launch the latest app after installing the prerequisites:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\run.ps1
```

`run.ps1` builds and opens the Debug version by default. It finds the output through MSBuild and closes any running copy of that same build before updating it. Add `-Configuration Release` for Release, or `-NoRestore` when your packages are already restored.

### A reminder for VS Code

> **Use the updated launch configurations:** open Run and Debug and choose **Cadenza Desktop (Debug x64)** for everyday development. Choose **Cadenza Desktop (Release x64)** when you want to check Release. Building Release does not update the Debug executable, and vice versa.

- **F5** saves your open files, rebuilds the selected configuration (including native audio), then starts that exact executable under the debugger.
- **Ctrl+F5** uses the same configuration and build step, without attaching the debugger.
- **Ctrl+Shift+B** rebuilds Debug by default. To build Release, use **Tasks: Run Build Task** and choose **build Cadenza Desktop (Release x64)**.

The build step closes any running copy of the matching executable so its files can be replaced. If the build fails, VS Code stops there instead of opening an old copy. These settings live in `.vscode/launch.json`, `.vscode/tasks.json`, and `.vscode/settings.json`; the tasks call `run.ps1 -BuildOnly -Rebuild`.

If you prefer the terminal, this builds the same Debug output used by F5:

```powershell
dotnet build desktop/Cadenza.Desktop.csproj -c Debug -p:Platform=x64
```

Close the running app first when building directly with `dotnet`. To handle that and launch the new build in one command, use `run.ps1` above.

### Just building the interface

If you?re working on the UI and don?t need to compile the audio engine:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -UiOnly
& .\desktop\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\Cadenza.Desktop.exe
```

If dependencies have already been restored, add `-NoRestore` to avoid contacting NuGet again. A first build needs network access for package restoration.

Normal desktop builds compile the Rust playback engine and copy its DLL beside the executable. The project finds Rust in its standard user install location even when the IDE has an older PATH. Use `run.ps1 -UiOnly` or `build.ps1 -UiOnly` to explicitly build the interface without compiling native audio. Publishing requires the DLL; `build.ps1 -Publish` builds and tests it with playback enabled before packaging. If Windows reports a missing audio DLL, rebuild with the command above and launch the executable in `artifacts/windows-x64`. If the DLL is present but a dependency cannot load, install the Microsoft Visual C++ x64 runtime.

Keep the whole publish folder together?the executable needs the files beside it. Windows CI also produces a zip when the build and checks pass, though it cannot confirm live Spotify playback.

## Publishing a release

After committing and pushing the changes you want to ship, push a version tag:

```powershell
# Example: an early testing release. Pick a new version for each release.
git tag v0.1.0-beta.1
git push origin v0.1.0-beta.1
```

The Windows workflow builds and tests that exact tag, publishes a self-contained app, and attaches **Cadenza-Setup.exe**, the optional portable **Cadenza-windows-x64.zip**, and a **SHA-256 checksum** for each to a GitHub Release. Tags with a suffix such as `-beta.1` become prereleases. A tag like `v0.1.0` becomes a stable release and is marked latest. Share the specific release page with testers, especially for prereleases.

When the workflow creates a release, it stays a draft until all downloads and checksums upload successfully. If you publish an empty release from GitHub while creating the tag, the workflow attaches the files after tests pass and preserves your preview setting and notes. If an upload fails, rerun the failed job to finish the draft. Published downloads are not overwritten; ship a new version tag for a fix. Ordinary branch pushes, pull requests, and manual workflow runs build downloadable Actions artifacts without publishing a Release. The workflow uses GitHub's built-in token, so no personal access token needs to be configured.

For a local package, run `build.ps1 -Publish` (optionally with `-Version 0.1.0-beta.1`). It writes the installer, portable ZIP, and checksums to `artifacts/` after checking the executable, native audio DLL, and compiled XAML resources. The installer is built with Inno Setup 6; the script downloads the pinned official compiler and checks its signature if it is not already installed. Test installation on a clean Windows machine before inviting a wider group.

### Code signing

Tag builds sign Cadenza's own files, the installer and its uninstaller with [Azure Artifact Signing](https://aka.ms/artifactsigning) (formerly Trusted Signing), so Windows shows Cadenza's publisher name instead of an "unknown publisher" warning. Until the settings below exist, releases are built unsigned and their notes say so. SmartScreen can still warn for the first few signed releases while Microsoft's reputation for the certificate builds up.

One-time setup:

1. **Signing account.** In the [Azure portal](https://portal.azure.com), register the `Microsoft.CodeSigning` resource provider on your subscription, then create an Artifact Signing account (Basic plan). Note its region's endpoint, such as `https://eus.codesigning.azure.net` for East US.
2. **Identity validation.** On the account, give yourself the *Artifact Signing Identity Verifier* role, then open **Identity validations** and request a public one (individual or organization). Microsoft checks your ID; this can take a few days.
3. **Certificate profile.** Once the validation is approved, create a **Public Trust** certificate profile that uses it.
4. **Identity for GitHub.** In Microsoft Entra ID, add an app registration (for example `cadenza-release-signing`). Under **Certificates & secrets > Federated credentials**, add a GitHub Actions credential for this repository with entity type **Environment** and name `release`. No client secret is needed.
5. **Permission to sign.** On the signing account's **Access control (IAM)**, give that app registration the *Artifact Signing Certificate Profile Signer* role.
6. **GitHub environment.** In the repository's **Settings > Environments**, create `release`, limit its deployment branches and tags to the tag pattern `v*`, and add these environment variables (none are secrets):

   | Variable | Value |
   |----------|-------|
   | `AZURE_CLIENT_ID` | The app registration's Application (client) ID |
   | `AZURE_TENANT_ID` | Your Directory (tenant) ID |
   | `CADENZA_SIGNING_ENDPOINT` | The signing account's endpoint |
   | `CADENZA_SIGNING_ACCOUNT` | The signing account's name |
   | `CADENZA_SIGNING_PROFILE` | The certificate profile's name |

After that, every `v*` tag is signed, and a signing failure stops the release instead of publishing unsigned files. To sign a local build, run `az login` with an account that has the signer role, set the three `CADENZA_SIGNING_*` variables, and run `build.ps1 -Publish -Sign`.

## Appearance

Open **Settings > Appearance** to choose Acrylic, Mica, or Solid. Acrylic is the default: it shows a live, blurred view of what?s behind the window, with a lighter tint so more of your desktop comes through. If you previously chose Wallpaper, that selection now uses Acrylic. Mica picks up your Windows wallpaper?s colors, while Solid gives you a plain background. Cadenza respects Windows transparency and high-contrast settings and falls back to Solid when effects are unavailable. Text and artwork stay fully opaque.

See [native application structure](docs/ARCHITECTURE.md) for the model, controller, service, and view boundaries.

## Connect your account

1. Open **Settings** in Cadenza and select **Connect Spotify**. Cadenza signs in through its own Spotify developer app, so there is no Client ID to enter.
2. Complete Spotify's consent screen in your system browser. No client secret is used. Reconnect after updating from the foundation build to grant the added `streaming` scope.
3. Select Play on a track. The first time, your browser asks you to approve playback once: Spotify's streaming servers reject tokens issued to developer apps, so playback signs in separately with the desktop client ID librespot uses (Spotify Premium required). Playback connects on demand; Pause, Next, Stop, volume, and seeking are in the bottom bar. Next consumes the first queued track. Queue progression follows native end-of-track events.

**Tester list.** Cadenza's Spotify app is in Spotify's development mode, which allows at most 25 Spotify accounts, each added by email by the app's owner: [developer dashboard](https://developer.spotify.com/dashboard) > the Cadenza app > **Settings** > **User Management**. An account that isn't on the list can finish signing in, but Spotify then refuses its requests (403), and Cadenza says so. Opening Cadenza to every Spotify user needs Spotify's extended quota, which Spotify currently grants only to established organizations.

**Your own developer app (optional).** Under **Settings > Connect Spotify > Use your own Spotify developer app**, enter a Client ID from your own [dashboard](https://developer.spotify.com/dashboard) app and the redirect URL you registered there. Leave the Client ID empty to go back to Cadenza's app. Endpoint availability depends on that app's current Spotify access. Forbidden endpoints show an actionable error. Your chosen port must be available during sign-in; the listener is stopped afterward. Sign-in times out after three minutes.

Tokens are stored in Windows Credential Manager under `Cadenza/<Client ID>`. Disconnect removes the saved sign-in and clears session data and queue history. Preferences save your own Client ID (if any), redirect URL, artist spacing, and appearance choice. Updating from the old project name requires reconnecting because credentials and preferences now use Cadenza. Queue contents are not saved to disk. Remove app access in your Spotify account settings if you also want to revoke authorization at Spotify.

The redirect URL can be chosen freely within [Spotify's redirect URI rules](https://developer.spotify.com/documentation/web-api/concepts/redirect_uri) and must match the registered URL. Spotify requires HTTPS except for explicit loopback IP addresses, and does not allow `localhost`. Cadenza currently receives callbacks through HTTP on `127.0.0.1`; choose any available port and path, for example `http://127.0.0.1:9000/signin`. A remote URL requires a different callback mechanism.

The library follows the original glass design: Sora headings and DM Sans text, a now-playing hero with an Up next preview, an overlapping playlist fan, and a Recently added shelf. The All/Liked filter and player heart keep likes for the current session; they do not change your saved Spotify library.

## Your listening queue

Use **+** beside a track to add it to the end of your queue. Right-click the same button (or press Shift+F10 while it has focus) and choose **Play next** to put it first. **Queue loaded tracks** adds the tracks currently loaded in your library, search, or playlist; load more first if you want to include another page.

Open **Queue** to see what's coming up. **Play queue** starts the first track, while a row's play button starts that particular occurrence and removes it from the upcoming list after loading succeeds. You can move tracks up or down, remove them, shuffle with your artist-spacing preference, or clear the list. **Undo** reverses edits, but doesn't bring back tracks that have already started playing. The player shows the upcoming count and total duration.

Duplicates are welcome. The queue holds up to 500 tracks, and a bulk add that would exceed that limit leaves the queue unchanged. It stays in memory for this session and clears when you disconnect or close Cadenza.

## Project layout

| Directory | Purpose |
| --- | --- |
| `desktop/Views/` | WinUI window, XAML, and native view code |
| `desktop/Models/` | Desktop preference values |
| `desktop/Services/` | Windows credential storage and preference persistence |
| `desktop/Converters/` | XAML artwork conversion |
| `core/Interfaces/` | Service contracts |
| `core/Models/` | Track, playlist, paging, queue and playback models, plus `Social/` and `Recommendations/` models |
| `core/Services/` | Implementations by feature: Catalog, Spotify, Playback, Recommendations, Social, Music, Sprites |
| `core/Exceptions/` | Service exceptions |
| `native/` | Rust DLL and command/event contract |
| `server/` | Optional Cadenza Friends server (ASP.NET Core + SQLite); see `server/DEPLOY-RASPBERRY-PI.md` |
| `tests/` | MSTest + Moq unit and integration tests, with Fakes and Fixtures folders |
| `ui-tests/` | End-to-end UI tests that drive the real app through Windows UI Automation (headless by default) |

Preferences live in a small JSON file for now. We?ll consider SQLite when the app has more data to keep between sessions. Spotify Web API data stays in C#; audio/session work belongs in Rust. Async functions do not cross the ABI: commands return promptly and C# Tasks complete when events arrive.

Code follows [docs/CODING-STANDARDS.md](docs/CODING-STANDARDS.md), which is based on the Campaign Deputy team standards. AI agents start from [AGENTS.md](AGENTS.md).

## Validation

```powershell
cargo test --locked --features playback --manifest-path native/Cargo.toml
dotnet test tests/Cadenza.UnitTests.csproj -c Release -nodeReuse:false --filter "TestCategory!=Native"
# Build the DLL and expose it to the Native tests (inconclusive without it):
cargo build --locked --release --features playback --manifest-path native/Cargo.toml
$env:PATH = (Join-Path $PWD "native\target\release") + ";" + $env:PATH
dotnet test tests/Cadenza.UnitTests.csproj -c Release -nodeReuse:false
```

The Windows script handles DLL placement. On Linux, set `LD_LIBRARY_PATH` to `native/target/release` for the Native tests. The Windows interface cannot be run on Linux.

## Playback validation still required

[librespot](https://github.com/librespot-org/librespot) is pinned to 0.8.0, with its compatible `vergen` 9.0.6 build dependency pinned and Cargo.lock committed. Windows selects Rodio explicitly; another platform never silently substitutes a pipe or null output. Persistent credential and audio caches are disabled in the Rust session. Librespot uses temporary files for stream buffering. The app disconnects and destroys that session before removing saved credentials.

On a Windows machine, verify launch, browser sign-in, audible playback of several tracks, pause/resume, seek, volume, next, natural queue progression, and disconnect during loading. Also test a missing output device and an expired/rejected token. These checks need an authorized Premium account and are not performed by CI. Internal protocols can change without a supported compatibility contract. Spotify's public Web API supplies metadata and controls rather than native audio streams.

Spotify's [developer policy](https://developer.spotify.com/policy) restricts replacement experiences and ML/AI ingestion of Spotify content. This project does not currently train models or analyze audio. The shuffle rule is an explicit queue-ordering preference, not a learned recommendation system.

We want Cadenza to use less memory, but we haven?t measured that yet. Compare full process-tree private memory, idle CPU, startup time, and prolonged listening under equivalent workloads after playback exists. Artwork uses bounded 360-pixel decoding and a record placeholder when covers are unavailable; lists and artwork shelves virtualize their items, API data is paged, and the queue is capped at 500 tracks.
