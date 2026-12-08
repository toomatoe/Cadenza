using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cadenza.Core.Interfaces;

namespace Cadenza.Core.Services.Diagnostics;

/// <summary>
/// BCL-only file log: one UTF-8 file per local day (<c>cadenza-YYYYMMDD.log</c>) with ISO timestamps.
/// Callers only enqueue; a single background task drains the queue and exits when it is empty, so an idle log
/// costs no thread, timer or file handle. Bounded in memory (<see cref="MaxPending"/>), per file and in file count.
/// </summary>
public sealed partial class FileLog : IAppLog
{
    public const long DefaultMaxFileBytes = 2 * 1024 * 1024;
    public const int DefaultKeepFiles = 7;
    public const int MaxPending = 1_000;
    private const string FilePrefix = "cadenza-";
    private const string FileExtension = ".log";
    private const string DateFormat = "yyyyMMdd";
    private const string Redacted = "[redacted]";
    private const string LevelInfo = "INFO";
    private const string LevelWarn = "WARN";
    private const string LevelError = "ERROR";
    // Room kept at the end of a full file for the final "log full" line.
    private const int FullLineReserve = 256;
    private const int MaxInnerDepth = 8;

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _folder;
    private readonly long _maxFileBytes;
    private readonly int _keepFiles;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentQueue<Entry> _queue = new();
    private readonly Lock _writeLock = new();
    private int _pending;
    private int _dropped;
    private int _draining;
    private string? _fullFile;
    private bool _pruned;

    public FileLog(string folder)
        : this(folder, DefaultMaxFileBytes, DefaultKeepFiles, TimeProvider.System)
    {
    }

    public FileLog(
        string folder,
        long maxFileBytes,
        int keepFiles,
        TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFileBytes, FullLineReserve * 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(keepFiles, 1);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _folder = folder;
        _maxFileBytes = maxFileBytes;
        _keepFiles = keepFiles;
        _timeProvider = timeProvider;
    }

    public void Info(string message) => Enqueue(LevelInfo, message, null);

    public void Warn(string message) => Enqueue(LevelWarn, message, null);

    public void Error(string message, Exception? exception = null) => Enqueue(LevelError, message, exception);

    public bool Flush(TimeSpan timeout)
    {
        try
        {
            return Task.Run(WriteQueued).Wait(timeout);
        }
        catch (Exception)
        {
            // Shutdown must not fail because the log couldn't be flushed.
            return false;
        }
    }

    /// <summary>Removes bearer tokens and token-like key/value pairs (Spotify tokens pass through this app).</summary>
    internal static string Redact(string text)
    {
        var withoutBearer = BearerPattern().Replace(text, "Bearer " + Redacted);

        return TokenValuePattern().Replace(withoutBearer, "${key}${separator}" + Redacted);
    }

    /// <summary>Exception type, message and stack, followed by every inner exception (all of them for aggregates).</summary>
    internal static string Describe(Exception error)
    {
        var text = new StringBuilder();
        AppendException(text, error, 0);

        return text.ToString().TrimEnd();
    }

    [GeneratedRegex(@"\bbearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerPattern();

    [GeneratedRegex(
        @"\b(?<key>access[_-]?token|refresh[_-]?token|id[_-]?token|client[_-]?secret|token)(?<separator>""?\s*[:=]\s*""?)[^\s""&,;}]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TokenValuePattern();

    private static void AppendException(StringBuilder text, Exception error, int depth)
    {
        if (depth > 0)
            text.Append("--- Inner exception: ");
        text.Append(error.GetType().FullName).Append(": ").AppendLine(error.Message);
        if (error.StackTrace is { } stack)
            text.AppendLine(stack);
        if (depth >= MaxInnerDepth)
            return;
        IEnumerable<Exception> inners = error switch
        {
            AggregateException aggregate => aggregate.InnerExceptions,
            { InnerException: { } inner } => [inner],
            _ => [],
        };
        foreach (var inner in inners)
            AppendException(text, inner, depth + 1);
    }

    private static string FileNameFor(DateTimeOffset time) =>
        FilePrefix + time.ToString(DateFormat, CultureInfo.InvariantCulture) + FileExtension;

    private static string Line(DateTimeOffset time, string level, string text) =>
        time.ToString("o", CultureInfo.InvariantCulture) + " " + level + " " + text + Environment.NewLine;

    private static string Format(Entry entry)
    {
        var text = entry.Message;
        if (entry.Error is not null)
        {
            try
            {
                text += Environment.NewLine + Describe(entry.Error);
            }
            catch (Exception)
            {
                // A broken Message or StackTrace override must not cost the rest of the entry.
                text += Environment.NewLine + entry.Error.GetType().FullName + ": (details unavailable)";
            }
        }

        return Line(entry.Time, entry.Level, Redact(text));
    }

    private void Enqueue(string level, string? message, Exception? error)
    {
        try
        {
            if (Interlocked.Increment(ref _pending) > MaxPending)
            {
                Interlocked.Decrement(ref _pending);
                Interlocked.Increment(ref _dropped);
                return;
            }

            _queue.Enqueue(new Entry(_timeProvider.GetLocalNow(), level, message ?? string.Empty, error));
            if (Interlocked.CompareExchange(ref _draining, 1, 0) == 0)
                _ = Task.Run(Drain);
        }
        catch (Exception)
        {
            // Logging must never take the app down.
        }
    }

    private void Drain()
    {
        while (true)
        {
            WriteQueued();
            Volatile.Write(ref _draining, 0);
            // An entry queued between the last dequeue and clearing the flag found the flag set and started no drain.
            if (_queue.IsEmpty || Interlocked.CompareExchange(ref _draining, 1, 0) != 0)
                return;
        }
    }

    private void WriteQueued()
    {
        lock (_writeLock)
        {
            while (_queue.TryPeek(out var head))
            {
                var path = Path.Combine(_folder, FileNameFor(head.Time));
                try
                {
                    WriteBatch(path);
                }
                catch (Exception)
                {
                    // Unwritable folder, full disk or a locked file: drop this batch rather than fail the app.
                    Discard(path);
                }
            }
        }
    }

    private void WriteBatch(string path)
    {
        if (path == _fullFile)
        {
            Discard(path);
            return;
        }

        Directory.CreateDirectory(_folder);
        var isNewFile = !File.Exists(path);
        using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            if (!TryAppendDropped(stream, path))
                return;

            while (_queue.TryPeek(out var entry) && Path.Combine(_folder, FileNameFor(entry.Time)) == path)
            {
                _queue.TryDequeue(out _);
                Interlocked.Decrement(ref _pending);
                if (!TryAppend(stream, Format(entry), path))
                    return;
            }

            // Entries dropped while this batch was written would otherwise wait for a later batch that may never come.
            if (!TryAppendDropped(stream, path))
                return;
        }

        if (isNewFile || !_pruned)
            Prune();
    }

    /// <summary>Writes one line counting entries dropped since the last notice, if any.</summary>
    /// <returns><see langword="false"/> once the file is full.</returns>
    private bool TryAppendDropped(FileStream stream, string path)
    {
        var dropped = Interlocked.Exchange(ref _dropped, 0);
        if (dropped == 0)
            return true;

        var notice = Line(_timeProvider.GetLocalNow(), LevelWarn, $"{dropped} log entries were dropped because the queue was full");

        return TryAppend(stream, notice, path);
    }

    /// <returns><see langword="false"/> once the file is full; the final "log full" line has then been written.</returns>
    private bool TryAppend(FileStream stream, string line, string path)
    {
        var bytes = _utf8.GetBytes(line);
        if (stream.Length + bytes.Length <= _maxFileBytes - FullLineReserve)
        {
            stream.Write(bytes);
            return true;
        }

        var limit = _maxFileBytes / 1024;
        var fullLine = Line(_timeProvider.GetLocalNow(), LevelWarn, $"log full ({limit} KB): nothing more is written to this file today");
        var fullBytes = _utf8.GetBytes(fullLine);
        if (stream.Length + fullBytes.Length <= _maxFileBytes)
            stream.Write(fullBytes);
        _fullFile = path;
        Discard(path);

        return false;
    }

    private void Discard(string path)
    {
        while (_queue.TryPeek(out var entry) && Path.Combine(_folder, FileNameFor(entry.Time)) == path)
        {
            _queue.TryDequeue(out _);
            Interlocked.Decrement(ref _pending);
        }
    }

    private void Prune()
    {
        _pruned = true;
        var expectedLength = FilePrefix.Length + DateFormat.Length + FileExtension.Length;
        var stale = Directory.EnumerateFiles(_folder, FilePrefix + "*" + FileExtension)
            .Where(file => Path.GetFileName(file).Length == expectedLength)
            .Order(StringComparer.OrdinalIgnoreCase)
            .SkipLast(_keepFiles)
            .ToList();
        foreach (var file in stale)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Open in an editor or a log viewer; try again when the next day's file is created.
            }
            catch (UnauthorizedAccessException)
            {
                // Same as above; retention is best effort.
            }
        }
    }

    private sealed class Entry
    {
        public Entry(
            DateTimeOffset time,
            string level,
            string message,
            Exception? error)
        {
            Time = time;
            Level = level;
            Message = message;
            Error = error;
        }

        public DateTimeOffset Time { get; }

        public string Level { get; }

        public string Message { get; }

        public Exception? Error { get; }
    }
}
