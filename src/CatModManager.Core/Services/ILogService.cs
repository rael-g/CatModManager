using System;

namespace CatModManager.Core.Services;

public interface ILogService
{
    event Action<LogEntry>? OnLog;

    /// <summary>
    /// The file being appended to, or null when nothing is being written — the log is optional and
    /// a directory that cannot be created is not a reason to refuse to start. Callers that offer to
    /// show it to the user have to handle the null.
    /// </summary>
    string? LogFilePath { get; }

    void Log(string message);
    void LogError(string message, Exception? ex = null);
}
