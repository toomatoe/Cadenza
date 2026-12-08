using Cadenza.Core.Services.Diagnostics;

namespace Cadenza.UnitTests.Diagnostics;

[TestClass]
public sealed class FileLogTests
{
    private static readonly TimeSpan _flushTimeout = TimeSpan.FromSeconds(10);
    private static readonly DateTimeOffset _start = new(2026, 3, 5, 10, 15, 30, TimeSpan.Zero);
    private static readonly string[] _newestSevenFiles =
    [
        "cadenza-20260104.log", "cadenza-20260105.log", "cadenza-20260106.log", "cadenza-20260107.log",
        "cadenza-20260108.log", "cadenza-20260109.log", "cadenza-20260110.log",
    ];
    private string _folder = string.Empty;

    [TestInitialize]
    public void CreateFolder() =>
        _folder = Path.Combine(Path.GetTempPath(), "cadenza-tests", Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void DeleteFolder()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [TestMethod]
    public void EntriesGoToADailyFileWithIsoTimestamps()
    {
        var log = CreateLog(new ManualTimeProvider(_start));

        log.Info("hello");
        log.Warn("careful");

        Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        var lines = File.ReadAllLines(Path.Combine(_folder, "cadenza-20260305.log"));
        Assert.HasCount(2, lines, "Line count");
        Assert.AreEqual("2026-03-05T10:15:30.0000000+00:00 INFO hello", lines[0], "First line");
        Assert.AreEqual("2026-03-05T10:15:30.0000000+00:00 WARN careful", lines[1], "Second line");
    }

    [TestMethod]
    public void ANewDayStartsANewFile()
    {
        var clock = new ManualTimeProvider(_start);
        var log = CreateLog(clock);

        log.Info("day one");
        clock.Advance(TimeSpan.FromDays(1));
        log.Info("day two");

        Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        StringAssert.Contains(File.ReadAllText(Path.Combine(_folder, "cadenza-20260305.log")), "day one", "First day");
        StringAssert.Contains(File.ReadAllText(Path.Combine(_folder, "cadenza-20260306.log")), "day two", "Second day");
    }

    [TestMethod]
    public void ErrorsIncludeTypeMessageStackAndInnerExceptions()
    {
        var log = CreateLog(new ManualTimeProvider(_start));
        var error = Capture(() => throw new InvalidOperationException("outer problem", new FormatException("inner problem")));

        log.Error("Playback failed", error);

        Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        var text = File.ReadAllText(Path.Combine(_folder, "cadenza-20260305.log"));
        StringAssert.Contains(text, "ERROR Playback failed", "Message");
        StringAssert.Contains(text, "System.InvalidOperationException: outer problem", "Outer exception");
        StringAssert.Contains(text, "--- Inner exception: System.FormatException: inner problem", "Inner exception");
        StringAssert.Contains(text, nameof(Capture), "Stack trace");
    }

    [TestMethod]
    public void TheDefaultFileCapIsTwoMegabytes()
    {
        const long TwoMegabytes = 2 * 1024 * 1024;
        var log = CreateLog(new ManualTimeProvider(_start));
        var path = Path.Combine(_folder, "cadenza-20260305.log");

        // Flush between rounds so the 1,000-entry queue cap never drops anything.
        for (var round = 0; round < 50; round++)
        {
            for (var index = 0; index < 500; index++)
                log.Info(new string('x', 100));
            Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        }

        var size = new FileInfo(path).Length;
        Assert.IsLessThanOrEqualTo(TwoMegabytes, size, "File exceeded 2 MB");
        Assert.IsGreaterThan(TwoMegabytes - 1024, size, "File stopped well short of 2 MB");
        StringAssert.Contains(File.ReadAllLines(path)[^1], "log full", "Final line");
    }

    [TestMethod]
    public void AFullFileEndsWithALogFullLineAndStopsGrowing()
    {
        const long MaxBytes = 4096;
        var log = new FileLog(_folder, MaxBytes, FileLog.DefaultKeepFiles, new ManualTimeProvider(_start));
        var path = Path.Combine(_folder, "cadenza-20260305.log");

        for (var index = 0; index < 200; index++)
            log.Info(new string('x', 100));
        Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        var sizeWhenFull = new FileInfo(path).Length;
        log.Info("after full");
        Assert.IsTrue(log.Flush(_flushTimeout), "Second flush timed out");

        Assert.IsLessThanOrEqualTo(MaxBytes, sizeWhenFull, "File exceeded its cap");
        Assert.AreEqual(sizeWhenFull, new FileInfo(path).Length, "File grew after it was full");
        StringAssert.Contains(File.ReadAllLines(path)[^1], "log full", "Final line");
    }

    [TestMethod]
    public void OnlyTheNewestSevenFilesAreKept()
    {
        Directory.CreateDirectory(_folder);
        for (var day = 1; day <= 9; day++)
            File.WriteAllText(Path.Combine(_folder, $"cadenza-202601{day:D2}.log"), "old");
        var log = CreateLog(new ManualTimeProvider(new DateTimeOffset(2026, 1, 10, 8, 0, 0, TimeSpan.Zero)));

        log.Info("today");

        Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        var names = Directory.GetFiles(_folder).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(_newestSevenFiles, names, "Kept files");
    }

    [TestMethod]
    [DataRow("Authorization: Bearer BQD.secret-Value_123")]
    [DataRow("GET https://api.example.com/me?token=secret-Value_123&market=US")]
    [DataRow("{\"access_token\":\"secret-Value_123\",\"expires_in\":3600}")]
    [DataRow("refresh_token=secret-Value_123")]
    [DataRow("refreshToken: secret-Value_123")]
    public void TokensAreRedacted(string message)
    {
        var log = CreateLog(new ManualTimeProvider(_start));

        log.Info(message);
        log.Error("Request failed", new HttpRequestException(message));

        Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        var text = File.ReadAllText(Path.Combine(_folder, "cadenza-20260305.log"));
        Assert.DoesNotContain("secret-Value_123", text, "Token leaked into the log");
        StringAssert.Contains(text, "[redacted]", "Redaction marker");
    }

    [TestMethod]
    public void OrdinaryTextIsNotRedacted()
    {
        var log = CreateLog(new ManualTimeProvider(_start));

        log.Info("Tokens refreshed; status code 200");

        Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        StringAssert.Contains(File.ReadAllText(Path.Combine(_folder, "cadenza-20260305.log")), "Tokens refreshed; status code 200", "Message");
    }

    [TestMethod]
    public void LoggingNeverThrowsWhenTheFolderIsUnwritable()
    {
        Directory.CreateDirectory(_folder);
        var blocker = Path.Combine(_folder, "not-a-folder");
        File.WriteAllText(blocker, "a file where the log folder should be");
        var log = CreateLog(new ManualTimeProvider(_start), Path.Combine(blocker, "logs"));

        log.Info("info");
        log.Warn("warn");
        log.Error("error", new InvalidOperationException("boom"));

        Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        Assert.IsFalse(Directory.Exists(Path.Combine(blocker, "logs")), "Log folder appeared");
    }

    [TestMethod]
    public void ManyCallsFromManyThreadsAreAllWrittenOrCountedAsDropped()
    {
        var log = CreateLog(new ManualTimeProvider(_start));

        Parallel.For(0, 2_000, index => log.Info($"entry {index}"));

        Assert.IsTrue(log.Flush(_flushTimeout), "Flush timed out");
        var lines = File.ReadAllLines(Path.Combine(_folder, "cadenza-20260305.log"));
        var written = lines.Count(line => line.Contains(" INFO entry ", StringComparison.Ordinal));
        var dropped = lines
            .Where(line => line.Contains("dropped", StringComparison.Ordinal))
            .Sum(line => int.Parse(line.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture));
        Assert.AreEqual(2_000, written + dropped, "Every entry is either written or counted");
    }

    private static Exception Capture(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            return error;
        }

        throw new AssertFailedException("Expected an exception");
    }

    private FileLog CreateLog(TimeProvider clock, string? folder = null) =>
        new(folder ?? _folder, FileLog.DefaultMaxFileBytes, FileLog.DefaultKeepFiles, clock);
}
