using System;

namespace CatModManager.PluginSdk;

/// <summary>
/// An <see cref="IFolderTarget"/> whose path is resolved on each read. The delegate is what makes a
/// registration outlive a game switch: the entry stays, the answer changes.
/// </summary>
public sealed class FolderTarget : IFolderTarget
{
    private readonly Func<string?> _resolve;

    public string Label { get; }
    public int    Order { get; }
    public string? Path => _resolve();

    public FolderTarget(string label, Func<string?> resolve, int order)
    {
        Label    = label;
        Order    = order;
        _resolve = resolve;
    }
}
