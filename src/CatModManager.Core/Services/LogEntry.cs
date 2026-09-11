namespace CatModManager.Core.Services;

/// <summary>
/// How much a line matters. Ordered, so a filter is a comparison rather than a list of cases.
/// </summary>
public enum LogLevel
{
    Info,
    Error,
}

/// <summary>
/// One line as the UI receives it: the text that was already formatted for display, and the level
/// it was raised at.
///
/// The level is carried rather than read back out of the text — a filter that looks
/// for "ERROR" in the line matches a mod, a path or a profile that happens to be named that.
/// </summary>
public readonly record struct LogEntry(LogLevel Level, string Text)
{
    public override string ToString() => Text;
}
