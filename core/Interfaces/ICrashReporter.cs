namespace Cadenza.Core.Interfaces;

/// <summary>Writes crash reports to disk and remembers which ones the user has been told about.</summary>
public interface ICrashReporter
{
    /// <summary>Writes a report synchronously, because it runs while the process is dying. Never throws.</summary>
    /// <param name="source">Which handler caught the exception, for example <c>AppDomain</c>.</param>
    /// <returns>The report's path, or <see langword="null"/> if it couldn't be written.</returns>
    string? Write(Exception exception, string source);

    /// <summary>Full paths of reports written since the last <see cref="MarkSeen"/>, oldest first. Never throws.</summary>
    IReadOnlyList<string> FindUnseen();

    /// <summary>Marks every current report as seen. Never throws.</summary>
    void MarkSeen();
}
