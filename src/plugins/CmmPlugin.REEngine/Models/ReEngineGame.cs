namespace CmmPlugin.REEngine.Models;

/// <summary>Which RE Engine game is installed, and what is known about modding it.</summary>
/// <param name="HasReFrameworkSupport">
/// Null for a title nobody has recorded an answer for, which is every game released after this
/// build. It is not the same as false: false is Street Fighter 6, where REFramework is known not to
/// work. Callers may report what they find on disk either way, but may only claim REFramework is
/// missing when this is true.
/// </param>
public record ReEngineGame(
    string GameId,
    string DisplayName,
    bool?  HasReFrameworkSupport);
