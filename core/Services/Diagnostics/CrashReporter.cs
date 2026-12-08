using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Cadenza.Core.Interfaces;

namespace Cadenza.Core.Services.Diagnostics;

/// <summary>
/// Writes one <c>crash-&lt;UTC yyyyMMdd-HHmmss&gt;.txt</c> per crash and keeps the newest <see cref="DefaultKeepReports"/>.
/// A marker file holds the name of the newest report the user has been told about.
/// </summary>
public sealed class CrashReporter : ICrashReporter
{
    public const int DefaultKeepReports = 20;
    private const string FilePrefix = "crash-";
    private const string FileExtension = ".txt";
    private const string SeenMarkerName = "seen.marker";

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _folder;
    private readonly string _appVersion;
    private readonly int _keepReports;
    private readonly TimeProvider _timeProvider;

    public CrashReporter(string folder, string appVersion)
        : this(folder, appVersion, DefaultKeepReports, TimeProvider.System)
    {
    }

    public CrashReporter(
        string folder,
        string appVersion,
        int keepReports,
        TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(appVersion);
        ArgumentOutOfRangeException.ThrowIfLessThan(keepReports, 1);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _folder = folder;
        _appVersion = appVersion;
        _keepReports = keepReports;
        _timeProvider = timeProvider;
    }

    private string SeenMarkerPath => Path.Combine(_folder, SeenMarkerName);

    public string? Write(Exception exception, string source)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var now = _timeProvider.GetUtcNow();
            var report = FileLog.Redact(Compose(exception, source, now));
            var path = WriteNewReport(now, report);
            Prune();

            return path;
        }
        catch (Exception)
        {
            // The process is already dying; a failed report must not replace the original exception.
            return null;
        }
    }

    public IReadOnlyList<string> FindUnseen()
    {
        try
        {
            var lastSeen = File.Exists(SeenMarkerPath) ? File.ReadAllText(SeenMarkerPath).Trim() : string.Empty;

            return ReportNames()
                .Where(name => string.CompareOrdinal(name, lastSeen) > 0)
                .Select(name => Path.Combine(_folder, name))
                .ToList();
        }
        catch (Exception)
        {
            // Telling the user about old crashes is a courtesy; never let it break startup.
            return [];
        }
    }

    public void MarkSeen()
    {
        try
        {
            var newest = ReportNames().LastOrDefault();
            if (newest is not null)
                File.WriteAllText(SeenMarkerPath, newest, _utf8);
        }
        catch (Exception)
        {
            // Worst case the same reports are mentioned again on the next launch.
        }
    }

    private static string? Uptime()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var uptime = DateTime.Now - process.StartTime;

            return uptime.ToString(@"d\.hh\:mm\:ss", CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            // Process information can be denied; the rest of the report still matters.
            return null;
        }
    }

    private static string DescribeSafely(Exception error)
    {
        try
        {
            return FileLog.Describe(error);
        }
        catch (Exception)
        {
            // A broken Message or StackTrace override must not lose the report.
            return error.GetType().FullName + ": (details unavailable)";
        }
    }

    private string Compose(Exception error, string source, DateTimeOffset now)
    {
        var text = new StringBuilder();
        text.AppendLine("Cadenza crash report");
        text.Append("Time (UTC): ").AppendLine(now.ToString("u", CultureInfo.InvariantCulture));
        text.Append("Source: ").AppendLine(source);
        text.Append("App version: ").AppendLine(_appVersion);
        text.Append("OS: ").AppendLine(RuntimeInformation.OSDescription);
        text.Append("OS version: ").AppendLine(Environment.OSVersion.VersionString);
        text.Append(".NET: ").AppendLine(RuntimeInformation.FrameworkDescription);
        text.Append("Architecture: ").AppendLine(RuntimeInformation.ProcessArchitecture.ToString());
        text.Append("Process uptime: ").AppendLine(Uptime() ?? "unknown");
        text.AppendLine();
        text.AppendLine(DescribeSafely(error));

        return text.ToString();
    }

    private string WriteNewReport(DateTimeOffset now, string report)
    {
        var stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        // Two crashes in one second get a suffix; '_' sorts after '.', so suffixed names stay newer.
        for (var attempt = 0; ; attempt++)
        {
            var suffix = attempt == 0 ? string.Empty : "_" + attempt.ToString("D3", CultureInfo.InvariantCulture);
            var path = Path.Combine(_folder, FilePrefix + stamp + suffix + FileExtension);
            try
            {
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                stream.Write(_utf8.GetBytes(report));

                return path;
            }
            catch (IOException) when (File.Exists(path) && attempt < 999)
            {
                // Name taken by an earlier crash in the same second; try the next suffix.
            }
        }
    }

    private List<string> ReportNames()
    {
        if (!Directory.Exists(_folder))
            return [];

        return Directory.EnumerateFiles(_folder, FilePrefix + "*" + FileExtension)
            .Select(file => Path.GetFileName(file))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private void Prune()
    {
        foreach (var name in ReportNames().SkipLast(_keepReports))
        {
            try
            {
                File.Delete(Path.Combine(_folder, name));
            }
            catch (IOException)
            {
                // Open in an editor; it is pruned after the next crash instead.
            }
            catch (UnauthorizedAccessException)
            {
                // Same as above; retention is best effort.
            }
        }
    }
}
