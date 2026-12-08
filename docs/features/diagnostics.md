# Diagnostics

The desktop app keeps a small local log and writes a crash report when it dies, so a problem can be investigated after the fact. Both are plain text, BCL only (no logging package), and created in `desktop/App.xaml.cs`, which exposes them as `App.Log` (`IAppLog`) and `App.Crashes` (`ICrashReporter`).

## Log

- **Where:** `%LOCALAPPDATA%\Cadenza\logs\cadenza-YYYYMMDD.log`, one file per local day.
- **What:** UTF-8 lines of `<ISO 8601 timestamp> <INFO|WARN|ERROR> <message>`. `Error(message, exception)` adds the exception's type, message and stack trace, then each inner exception (every one, for an `AggregateException`). Logged today: startup and window close, unobserved task exceptions, failed page requests (`RunAsync`), failed playback commands, and native playback error codes. Other features log through `App.Log` as they adopt it.
- **Never in the way:** `Info`, `Warn` and `Error` only put the entry on an in-memory queue and never throw. One background task writes the queue and exits when it is empty, so an idle log uses no thread, timer or open file. If more than 1,000 entries are waiting, new ones are dropped and counted, and the count is written as a `WARN` line once the writer catches up. If the folder can't be written (full disk, locked file), entries are dropped silently.
- **Limits:** each file stops at 2 MB with a final `log full` line, and nothing more is written to it that day. Only the newest 7 files are kept; older ones are deleted when a new day's file starts.
- **Shutdown:** `Flush(timeout)` waits for the queue to drain. The app calls it with a 2-second limit when the main window closes and after a crash.

## Crash reports

- **Where:** `%LOCALAPPDATA%\Cadenza\crashes\crash-<UTC yyyyMMdd-HHmmss>.txt` (a `_001`-style suffix if two crashes share a second).
- **When:** `Application.UnhandledException` (the app still terminates; `Handled` stays false) and `AppDomain.CurrentDomain.UnhandledException`. The same exception seen by both handlers is reported once. Unobserved task exceptions are logged as errors and marked observed, with no crash report.
- **What:** app version, OS description and version, .NET version, process architecture and uptime, which handler caught it, and the full exception with inner exceptions. The report is written synchronously because the process is about to exit.
- **Limits:** the newest 20 reports are kept.
- **Next launch:** `FindUnseen()` returns reports newer than the `seen.marker` file in the same folder, and `MarkSeen()` moves the marker to the newest report. When the window loads and there is an unseen report, Cadenza shows a warning notice once. The report is marked seen only when the user closes that notice; if another notice replaces it first, it shows again on the next launch. **Settings > Open logs and crash reports** opens `%LOCALAPPDATA%\Cadenza` in Explorer.

## Privacy

- Everything stays on this device. Nothing is uploaded yet.
- Spotify tokens pass through this app, so before anything is written, both the log and crash reports replace `Bearer <token>` and token-like values (`access_token`, `refresh_token`, `id_token`, `client_secret`, `token=` in a query string, including camelCase and JSON forms) with `[redacted]`.
- Don't log personal data you wouldn't want in a support attachment, such as message contents or file paths outside the app's folders.

## Adding an uploader later

Callers depend only on `IAppLog` and `ICrashReporter`. An uploader can be added behind those interfaces (for example a log that forwards to `FileLog` and a remote sink, or a service that sends `FindUnseen()` reports with the user's consent) without changing any caller.
