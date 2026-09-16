using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace CatModManager.Theme;

/// <summary>
/// Runs the body of an event handler, so that a failure inside it is reported instead of ending the
/// process.
///
/// An <c>async void</c> method has no caller to return an exception to: anything thrown after the
/// first <c>await</c> is raised on the thread pool, and an unhandled exception there kills the
/// application. A handler is the one place the language forces that signature, so the signature
/// exists here once, guarded, and nowhere else.
/// </summary>
public static class CmmHandler
{
    /// <summary>
    /// Where a failed handler is reported. Set once at startup; until it is, a failure is swallowed
    /// rather than fatal, which is the same trade every handler was already making by hand.
    /// </summary>
    public static Action<string, Exception>? Report { get; set; }

    /// <summary>
    /// Runs <paramref name="body"/> and reports whatever escapes it.
    /// </summary>
    /// <param name="handler">
    /// Filled in by the compiler with the calling method's name, which is what identifies the
    /// handler in the log.
    /// </param>
    public static async void Run(Func<Task> body, [CallerMemberName] string handler = "")
    {
        try
        {
            await body();
        }
        catch (Exception ex)
        {
            Report?.Invoke(handler, ex);
        }
    }
}
