namespace CatModManager.Ui.ViewModels;

/// <summary>
/// Who a mount belongs to, so that a launch ending does not undo a mount that was not its to undo.
///
/// Two origins, and they do not behave alike: a mount the user asked for comes down only by
/// Unmount, while one made so a game or a tool could run comes down when the last thing that needed
/// it is gone. A launch that never reports closing simply never releases, and what is left is the
/// Unmount button — failing towards staying mounted.
///
/// In memory only. A session that died leaves no holders behind, which is what makes every mount
/// found at startup the user's.
/// </summary>
public sealed class MountOwnership
{
    private int _holders;

    /// <summary>Whether the mount came from the user pressing Mount.</summary>
    public bool IsTheUsers { get; private set; }

    /// <summary>How many launches are currently relying on the mount.</summary>
    public int Holders => _holders;

    /// <summary>The user pressed Mount.</summary>
    public void TakenByTheUser() => IsTheUsers = true;

    /// <summary>A game or tool is about to run and needs the mount up.</summary>
    public void HeldForALaunch() => _holders++;

    /// <returns>Whether nothing needs the mount any more, so it may come down.</returns>
    public bool ReleasedByALaunch()
    {
        if (_holders > 0) _holders--;
        return _holders == 0 && !IsTheUsers;
    }

    /// <summary>
    /// The mount is down. Unmount is the last word whatever the count says, so this is also what
    /// the button calls.
    /// </summary>
    public void Released()
    {
        _holders   = 0;
        IsTheUsers = false;
    }
}
