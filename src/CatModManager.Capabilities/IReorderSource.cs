using CatModManager.PluginSdk;
using System.Collections.Generic;

namespace CatModManager.Capabilities;

/// <summary>
/// A list whose order the user is allowed to change by dragging. Implement it over whatever already
/// holds the order — this asks for the four things a drag needs and nothing about how the list is
/// stored, sorted or saved.
/// </summary>
/// <typeparam name="T">The row, as the list's ItemsSource yields it.</typeparam>
[ImplementedBy(ImplementedBy.Plugins)]
public interface IReorderSource<T> where T : class
{
    /// <summary>
    /// Whether a press should start a drag at all. A list sorted by name has no drop position that
    /// means anything, so the answer is read on every press rather than captured once.
    /// </summary>
    bool CanReorder { get; }

    /// <summary>The rows as they are displayed, in display order.</summary>
    IReadOnlyList<T> Items { get; }

    /// <summary>The drag has begun and <paramref name="held"/> is the row under the pointer.</summary>
    void Begin(T held);

    /// <summary>
    /// Moves <paramref name="held"/> to where <paramref name="displaced"/> sits, one place at a
    /// time. It must edit <see cref="Items"/> in place: rebuilding the collection tears down the row
    /// containers the drag is measuring itself against.
    /// </summary>
    void MovePast(T held, T displaced);

    /// <summary>
    /// The drag is over, however it ended — dropped, cancelled, or released outside the list. This
    /// is where the new order is persisted.
    /// </summary>
    void End();
}
