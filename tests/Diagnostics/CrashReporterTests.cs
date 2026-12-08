using System.Runtime.InteropServices;
using Cadenza.Core.Services.Diagnostics;

namespace Cadenza.UnitTests.Diagnostics;

[TestClass]
public sealed class CrashReporterTests
{
    private const string AppVersion = "1.2.3-test";
    private const string Source = "AppDomain";
    private static readonly DateTimeOffset _start = new(2026, 3, 5, 10, 15, 30, TimeSpan.Zero);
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
    public void ReportHoldsEnvironmentSourceAndFullException()
    {
        var reporter = CreateReporter(new ManualTimeProvider(_start));
        var error = Capture(() => throw new InvalidOperationException("outer problem", new FormatException("inner problem")));

        var path = reporter.Write(error, Source);

        Assert.IsNotNull(path, "Report not written");
        Assert.AreEqual("crash-20260305-101530.txt", Path.GetFileName(path), "File name");
        var text = File.ReadAllText(path);
        StringAssert.Contains(text, "App version: " + AppVersion, "App version");
        StringAssert.Contains(text, "OS: " + RuntimeInformation.OSDescription, "OS");
        StringAssert.Contains(text, ".NET: " + RuntimeInformation.FrameworkDescription, ".NET version");
        StringAssert.Contains(text, "Process uptime: ", "Uptime");
        StringAssert.Contains(text, "Source: " + Source, "Source");
        StringAssert.Contains(text, "System.InvalidOperationException: outer problem", "Outer exception");
        StringAssert.Contains(text, "System.FormatException: inner problem", "Inner exception");
        StringAssert.Contains(text, nameof(Capture), "Stack trace");
    }

    [TestMethod]
    public void TokensInTheExceptionAreRedacted()
    {
        var reporter = CreateReporter(new ManualTimeProvider(_start));

        var path = reporter.Write(new HttpRequestException("GET /me?access_token=secret123 failed"), Source);

        Assert.IsNotNull(path, "Report not written");
        Assert.DoesNotContain("secret123", File.ReadAllText(path), "Token leaked into the report");
    }

    [TestMethod]
    public void TwoCrashesInOneSecondKeepBothReports()
    {
        var reporter = CreateReporter(new ManualTimeProvider(_start));

        var first = reporter.Write(new InvalidOperationException("first"), Source);
        var second = reporter.Write(new InvalidOperationException("second"), Source);

        Assert.IsNotNull(first, "First report");
        Assert.IsNotNull(second, "Second report");
        Assert.AreNotEqual(first, second, "Reports share a path");
        Assert.HasCount(2, reporter.FindUnseen(), "Unseen reports");
    }

    [TestMethod]
    public void OnlyTheNewestTwentyReportsAreKept()
    {
        var clock = new ManualTimeProvider(_start);
        var reporter = CreateReporter(clock);

        for (var index = 0; index < 25; index++)
        {
            reporter.Write(new InvalidOperationException($"crash {index}"), Source);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        var names = Directory.GetFiles(_folder, "crash-*.txt").Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.HasCount(CrashReporter.DefaultKeepReports, names, "Report count");
        Assert.AreEqual("crash-20260305-101535.txt", names[0], "Oldest kept report");
        Assert.AreEqual("crash-20260305-101554.txt", names[^1], "Newest report");
    }

    [TestMethod]
    public void FindUnseenReturnsOnlyReportsAfterMarkSeen()
    {
        var clock = new ManualTimeProvider(_start);
        var reporter = CreateReporter(clock);
        reporter.Write(new InvalidOperationException("old"), Source);
        clock.Advance(TimeSpan.FromMinutes(1));
        reporter.Write(new InvalidOperationException("also old"), Source);

        var beforeMarking = reporter.FindUnseen();
        reporter.MarkSeen();
        var afterMarking = reporter.FindUnseen();
        clock.Advance(TimeSpan.FromMinutes(1));
        var latest = reporter.Write(new InvalidOperationException("new"), Source);

        Assert.HasCount(2, beforeMarking, "Unseen before marking");
        Assert.IsEmpty(afterMarking, "Unseen after marking");
        CollectionAssert.AreEqual(new[] { latest }, reporter.FindUnseen().ToArray(), "Unseen after a new crash");
    }

    [TestMethod]
    public void NothingIsUnseenWhenNoReportExists()
    {
        var reporter = CreateReporter(new ManualTimeProvider(_start));

        reporter.MarkSeen();

        Assert.IsEmpty(reporter.FindUnseen(), "Unseen reports");
    }

    [TestMethod]
    public void WriteReturnsNullInsteadOfThrowingWhenTheFolderIsUnwritable()
    {
        Directory.CreateDirectory(_folder);
        var blocker = Path.Combine(_folder, "not-a-folder");
        File.WriteAllText(blocker, "a file where the crash folder should be");
        var reporter = new CrashReporter(Path.Combine(blocker, "crashes"), AppVersion, CrashReporter.DefaultKeepReports, new ManualTimeProvider(_start));

        var path = reporter.Write(new InvalidOperationException("boom"), Source);

        Assert.IsNull(path, "Report path");
        Assert.IsEmpty(reporter.FindUnseen(), "Unseen reports");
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

    private CrashReporter CreateReporter(TimeProvider clock) =>
        new(_folder, AppVersion, CrashReporter.DefaultKeepReports, clock);
}
