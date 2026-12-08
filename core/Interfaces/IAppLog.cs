using System.Diagnostics.CodeAnalysis;

namespace Cadenza.Core.Interfaces;

/// <summary>
/// Local diagnostics log. Calls never block on disk and never throw; entries are written in the background.
/// </summary>
public interface IAppLog
{
    void Info(string message);

    void Warn(string message);

    /// <summary>Logs <paramref name="message"/> plus the exception's type, message, stack and inner exceptions.</summary>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "Error is the conventional log-level name and C# is the only consumer; VB's Error keyword doesn't apply.")]
    void Error(string message, Exception? exception = null);

    /// <summary>Waits up to <paramref name="timeout"/> for queued entries to reach disk (call on shutdown).</summary>
    /// <returns><see langword="true"/> if the queue was drained in time (entries an unwritable disk refused are dropped).</returns>
    bool Flush(TimeSpan timeout);
}
