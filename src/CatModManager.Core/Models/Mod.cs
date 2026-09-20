using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CatModManager.PluginSdk;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CatModManager.Core.Models;

/// <summary>
/// One row of the mod list: what was installed, where it sits on disk, and where it stands in the
/// order. It is also the bound UI item, so it carries the transient state of an install in progress.
/// </summary>
public class Mod : ObservableObject, IModInfo
{
    private string _name = string.Empty;
    public string Name 
    { 
        get => _name; 
        set => SetProperty(ref _name, value); 
    }

    private string _modRootPath = string.Empty;
    public string ModRootPath 
    { 
        get => _modRootPath; 
        set => SetProperty(ref _modRootPath, value); 
    }

    private int _priority;
    public int Priority 
    { 
        get => _priority; 
        set => SetProperty(ref _priority, value); 
    }

    private bool _isEnabled = true;
    public bool IsEnabled 
    { 
        get => _isEnabled; 
        set => SetProperty(ref _isEnabled, value); 
    }

    public bool IsDirectory => Directory.Exists(ModRootPath);

    public const string NoGroup = "Uncategorized";

    private readonly ObservableCollection<string> _groups = new() { NoGroup };

    private string _group = NoGroup;

    /// <summary>
    /// The mod's main group: the one the list sections by and the one a mod always has. Setting it
    /// promotes — the mod joins the group if it is not in it, and keeps every group it was already
    /// in. Use <see cref="LeaveGroup"/> to drop one. Blank is read as <see cref="NoGroup"/>.
    /// </summary>
    public string Group
    {
        get => _group;
        set
        {
            var wanted = Normalize(value);
            if (string.Equals(wanted, _group, StringComparison.Ordinal)) return;

            // The membership is settled before the change is announced: whoever listens for the main
            // group reads the groups, and would read the previous ones.
            if (!Contains(wanted)) _groups.Add(wanted);
            DropNoGroup();

            SetProperty(ref _group, wanted);
        }
    }

    /// <summary>
    /// Takes away "no group" once the mod is in a real one. It is the absence of a group, so it
    /// cannot sit beside one.
    /// </summary>
    private void DropNoGroup()
    {
        if (_groups.Count > 1) Remove(NoGroup);
    }

    /// <summary>
    /// Every group this mod belongs to, its main one included. Join and leave through
    /// <see cref="JoinGroup"/> and <see cref="LeaveGroup"/>, which keep the main group a member.
    /// </summary>
    public IReadOnlyList<string> Groups => _groups;

    /// <summary>Every group the mod is in, as the list column shows it.</summary>
    public string GroupsLabel => string.Join(", ", _groups);

    /// <summary>
    /// Adds a group the mod is not already in. Blank and duplicates are ignored. Joining the first
    /// real group also makes it the main one, since "no group" stops being an answer.
    /// </summary>
    public void JoinGroup(string group)
    {
        var wanted = Normalize(group);
        if (Contains(wanted)) return;

        if (string.Equals(_group, NoGroup, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(wanted, NoGroup, StringComparison.OrdinalIgnoreCase))
        {
            Group = wanted;
            return;
        }

        _groups.Add(wanted);
        DropNoGroup();
    }

    /// <summary>
    /// Swaps one group for another in place. The main group stays the main one, renaming onto a
    /// group the mod is already in merges the two, and a rename that only changes case still
    /// rewrites the stored name. Does nothing when the mod is not in the group.
    /// </summary>
    public void RenameGroup(string from, string to)
    {
        var oldName = Normalize(from);
        var newName = Normalize(to);
        if (string.Equals(oldName, newName, StringComparison.Ordinal) || !Remove(oldName)) return;

        if (!Contains(newName)) _groups.Add(newName);
        DropNoGroup();

        if (string.Equals(oldName, _group, StringComparison.OrdinalIgnoreCase))
            SetProperty(ref _group, newName, nameof(Group));
    }

    /// <summary>
    /// Drops a group. Leaving the main group promotes another one the mod is in, or
    /// <see cref="NoGroup"/> when it was the only one — a mod never points at a group it left.
    /// </summary>
    public void LeaveGroup(string group)
    {
        var wanted = Normalize(group);
        if (!Remove(wanted)) return;

        if (!string.Equals(wanted, _group, StringComparison.OrdinalIgnoreCase)) return;

        var promoted = _groups.Count > 0 ? _groups[0] : NoGroup;
        SetProperty(ref _group, promoted, nameof(Group));
        if (!Contains(promoted)) _groups.Add(promoted);
    }

    /// <summary>
    /// Replaces the whole membership, with <paramref name="main"/> as the main group. Used when the
    /// mod is read back from storage, where the two are kept apart.
    /// </summary>
    public void SetGroups(string main, IEnumerable<string> others)
    {
        var wanted = Normalize(main);

        _groups.Clear();
        _groups.Add(wanted);
        foreach (var other in others) JoinGroup(other);

        SetProperty(ref _group, wanted, nameof(Group));
    }

    private static string Normalize(string? group) =>
        string.IsNullOrWhiteSpace(group) ? NoGroup : group.Trim();

    private bool Contains(string group) =>
        _groups.Any(g => string.Equals(g, group, StringComparison.OrdinalIgnoreCase));

    private bool Remove(string group)
    {
        for (int i = 0; i < _groups.Count; i++)
            if (string.Equals(_groups[i], group, StringComparison.OrdinalIgnoreCase))
            {
                _groups.RemoveAt(i);
                return true;
            }
        return false;
    }

    private string _version = "1.0.0";
    public string Version 
    { 
        get => _version; 
        set => SetProperty(ref _version, value); 
    }

    private bool _isPinned;
    /// <summary>
    /// Whether this mod is held in the high-priority band: above every unpinned mod, and orderable
    /// against the other pinned ones. Set it through <c>ModListViewModel.SetPinned</c>, which moves
    /// the row into the band — assigning it here alone leaves the list out of order.
    /// </summary>
    public bool IsPinned
    {
        get => _isPinned;
        set => SetProperty(ref _isPinned, value);
    }

    private string? _mountPointId;
    public string? MountPointId 
    { 
        get => _mountPointId; 
        set => SetProperty(ref _mountPointId, value); 
    }

    private string? _mountPointDisplayName;
    public string? MountPointDisplayName 
    { 
        get => _mountPointDisplayName; 
        set => SetProperty(ref _mountPointDisplayName, value); 
    }

    private bool _isInstalling;
    public bool IsInstalling 
    { 
        get => _isInstalling; 
        set => SetProperty(ref _isInstalling, value); 
    }

    private bool _isDragging;
    /// <summary>True while this row is being dragged, so the list can show which one is moving.</summary>
    public bool IsDragging
    {
        get => _isDragging;
        set => SetProperty(ref _isDragging, value);
    }

    private string? _installError;
    /// <summary>
    /// Why the last install attempt failed, or null if it did not. Set this instead of dropping the
    /// row: a mod whose install threw has nothing on disk, so a rescan cannot rediscover it, and
    /// removing it leaves the user with a row that appeared and vanished. A mod carrying one is
    /// held out of the mount until someone looks at it.
    /// </summary>
    public string? InstallError
    {
        get => _installError;
        set
        {
            if (SetProperty(ref _installError, value))
                OnPropertyChanged(nameof(HasInstallError));
        }
    }

    public bool HasInstallError => !string.IsNullOrEmpty(_installError);

    /// <summary>Neither mountable nor countable as active.</summary>
    public bool IsUsable => !HasInstallError;

    private bool _isOverwrite;
    /// <summary>
    /// Whether CMM made this mod rather than the user installing it: the folder holding what was
    /// captured out of the game folder. It deploys like any other mod; what it changes is that
    /// deleting the row would throw away files the user asked to keep.
    ///
    /// Comes from the registry when the mods folder is scanned, so the name is free to be anything.
    /// </summary>
    public bool IsOverwrite
    {
        get => _isOverwrite;
        set => SetProperty(ref _isOverwrite, value);
    }

    private double _installProgress;
    public double InstallProgress 
    { 
        get => _installProgress; 
        set => SetProperty(ref _installProgress, value); 
    }

    private System.Threading.CancellationTokenSource? _installCts;

    public void SetInstallCancellationTokenSource(System.Threading.CancellationTokenSource cts)
    {
        _installCts = cts;
    }

    private IRelayCommand? _cancelInstallCommand;
    
    public IRelayCommand CancelInstallCommand => _cancelInstallCommand ??= new RelayCommand(CancelInstall);

    public void CancelInstall()
    {
        if (_installCts != null)
        {
            _installCts.Cancel();
        }
    }

    public Mod()
    {
        _groups.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(Groups));
            OnPropertyChanged(nameof(GroupsLabel));
        };
    }

    public Mod(string name, string modRootPath, int priority, string group = NoGroup, string version = "1.0.0")
        : this()
    {
        Name = name;
        ModRootPath = modRootPath;
        Priority = priority;
        Group = group;
        Version = version;
    }
}
