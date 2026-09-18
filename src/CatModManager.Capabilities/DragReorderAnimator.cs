using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace CatModManager.Capabilities;

/// <summary>
/// Drives the visuals of a drag-to-reorder: the held row follows the pointer continuously, and the
/// rows it displaces slide into their new places instead of jumping.
///
/// The row being dragged is detached from its slot by a <see cref="Visual.RenderTransform"/> that is
/// recomputed on every pointer event, so it stays glued to the cursor rather than only catching up
/// when the order changes. The slot it left keeps its place in the layout and simply draws empty.
///
/// Displaced rows are animated with the standard FLIP trick: measure where the row sits, let the
/// list reorder, then immediately offset the row back to where it just was and release it to the
/// transition. The eye sees a slide; the layout was never anything but instantaneous.
///
/// Swaps are decided by comparing the held row's centre against the *midpoint* of the neighbouring
/// slot, not by hit-testing whatever is under the pointer. That distinction is what stops the
/// flicker: after a swap the two rows have exchanged slots, so undoing it requires travelling back
/// across a full row height. Hit-testing has no such gap — a pointer resting near a boundary, or
/// moving fast enough that one event spans several rows, would resolve alternately to one row and
/// then the other and the pair would visibly oscillate.
/// </summary>
internal sealed class DragReorderAnimator<T> where T : class
{
    private const double SettleMilliseconds = 140;

    private ListBox? _list;
    private IReorderSource<T>? _source;
    private T? _dragged;

    /// <summary>Where inside the row the pointer grabbed it, so it does not jump on pick-up.</summary>
    private double _grabOffset;

    /// <summary>Every container given a transform, so all of them can be handed back untouched.</summary>
    private readonly HashSet<ListBoxItem> _touched = new();

    /// <summary>Where the pointer was last seen, so the edge scroll can keep working without it moving.</summary>
    private double _pointerY;

    private DispatcherTimer? _scroller;

    public bool IsActive => _dragged != null;

    public void Begin(ListBox list, IReorderSource<T> source, T item, double pointerY)
    {
        _list = list;
        _source = source;
        _dragged = item;
        _touched.Clear();

        var container = ContainerOf(item);
        _grabOffset = container == null ? 0 : pointerY - LayoutTop(container);

        if (container != null)
        {
            // Lifted above its neighbours: while it follows the pointer it overlaps them, and a row
            // that slid underneath the one being carried would read as the wrong one moving.
            container.ZIndex = 100;
            _touched.Add(container);
        }
    }

    /// <summary>Reconciles the list and the held row's position with the pointer at <paramref name="pointerY"/>.</summary>
    public void Update(double pointerY)
    {
        if (_list == null || _source == null || _dragged == null) return;

        _pointerY = pointerY;
        KeepScrolling();

        double desiredTop = pointerY - _grabOffset;

        // Loop rather than swap once. Each pass moves at most one place, so a fast drag — or a run
        // of pointer events coalesced into one — still lands where the pointer actually is instead
        // of falling a row behind and staying there.
        for (int guard = 0; guard < 128; guard++)
        {
            if (!TrySwapTowards(desiredTop)) break;
        }

        Follow(desiredTop);
    }

    /// <summary>Swaps the held row one place towards <paramref name="desiredTop"/>; false when settled.</summary>
    private bool TrySwapTowards(double desiredTop)
    {
        var container = ContainerOf(_dragged!);
        if (container == null) return false;

        int index = IndexOf(_dragged!);
        if (index < 0) return false;

        double centre = desiredTop + container.Bounds.Height / 2;

        if (index + 1 < _source.Items.Count &&
            ContainerOf(_source.Items[index + 1]) is { } below &&
            centre > LayoutTop(below) + below.Bounds.Height / 2)
        {
            SwapWith(_source.Items[index + 1]);
            return true;
        }

        if (index - 1 >= 0 &&
            ContainerOf(_source.Items[index - 1]) is { } above &&
            centre < LayoutTop(above) + above.Bounds.Height / 2)
        {
            SwapWith(_source.Items[index - 1]);
            return true;
        }

        return false;
    }

    /// <summary>Reorders past <paramref name="displaced"/> and slides it into the vacated slot.</summary>
    private void SwapWith(T displaced)
    {
        var before = ContainerOf(displaced);
        double beforeTop = before == null ? double.NaN : LayoutTop(before);

        _source!.MovePast(_dragged!, displaced);

        // The transform has to be applied against the post-reorder layout, and reordering an
        // ItemsSource does not lay out synchronously.
        _list!.UpdateLayout();

        if (double.IsNaN(beforeTop)) return;

        var after = ContainerOf(displaced);
        if (after == null) return;

        double delta = beforeTop - LayoutTop(after);
        if (Math.Abs(delta) < 0.5) return;

        // Snap back to the old position with transitions off — animating *into* the offset would
        // show the row drifting away from where it belongs before coming back.
        after.Transitions = null;
        after.RenderTransform = Translate(delta);
        _touched.Add(after);

        // Released a frame later, once the offset above has actually been rendered. Setting both in
        // one pass would collapse to no visible change at all.
        Dispatcher.UIThread.Post(() =>
        {
            if (!_touched.Contains(after)) return;
            after.Transitions = SettleTransition();
            after.RenderTransform = TransformOperations.Identity;
        }, DispatcherPriority.Render);
    }

    /// <summary>Pins the held row under the pointer, whatever slot it currently occupies.</summary>
    private void Follow(double desiredTop)
    {
        var container = ContainerOf(_dragged!);
        if (container == null) return;

        // No transition here on purpose: the held row must track the pointer exactly. Easing it
        // would make it lag behind the cursor, which reads as the drag being unresponsive.
        container.Transitions = null;
        container.ZIndex = 100;
        container.RenderTransform = Translate(desiredTop - LayoutTop(container));
        _touched.Add(container);
    }

    // ── Carrying a row past the edge of the viewport ─────────────────────────

    /// <summary>
    /// How close to an edge the pointer has to be before the list starts carrying the row onwards,
    /// and how many rows a second it travels at the very edge. Outside the band nothing happens, so
    /// an ordinary drag within the list never scrolls by accident.
    /// </summary>
    private const double EdgeBand = 32;
    private const double RowsPerSecondAtTheEdge = 14;
    private const double RowsPerSecondAtTheBand = 3;

    /// <summary>
    /// Starts, retimes or stops the carry that follows a pointer held against an edge.
    ///
    /// A timer, because the pointer stops producing events the moment it stops moving, and holding
    /// it still against the edge is exactly the gesture: without one, the reach of a drag is
    /// whatever was on screen when it began.
    /// </summary>
    private void KeepScrolling()
    {
        double rate = EdgeSpeed();
        if (rate == 0)
        {
            StopScrolling();
            return;
        }

        var interval = TimeSpan.FromSeconds(1 / Math.Abs(rate));

        if (_scroller != null)
        {
            _scroller.Interval = interval;
            return;
        }

        _scroller = new DispatcherTimer(interval, DispatcherPriority.Render, (_, _) => ScrollStep());
        _scroller.Start();
    }

    private void StopScrolling()
    {
        _scroller?.Stop();
        _scroller = null;
    }

    /// <summary>
    /// Carries the held row one place further in the direction the pointer is leaning, and brings
    /// the list along so the row stays under the pointer.
    ///
    /// One row at a time, rather than a distance in pixels: the order only moves a place at a time,
    /// so a scroll measured in pixels outruns it, and a held row left behind the viewport has no
    /// container, stops swapping, and the drag becomes a plain scroll.
    ///
    /// Internal so the gesture can be tested a step at a time — driving it by the clock would make
    /// the test a race.
    /// </summary>
    /// <returns>False when the row is already at that end of the list, which stops the timer.</returns>
    internal bool ScrollStep()
    {
        if (_list == null || _source == null || _dragged == null) return false;

        int direction = Math.Sign(EdgeSpeed());
        int index     = IndexOf(_dragged);
        int target    = index + direction;

        if (direction == 0 || index < 0 || target < 0 || target >= _source.Items.Count)
        {
            StopScrolling();
            return false;
        }

        SwapWith(_source.Items[target]);

        _list.ScrollIntoView(target);
        _list.UpdateLayout();

        Follow(_pointerY - _grabOffset);
        return true;
    }

    /// <summary>
    /// Rows per second, negative towards the top and zero away from both edges. Faster the deeper
    /// into the band the pointer is, so how fast the list runs is the user's to choose.
    /// </summary>
    private double EdgeSpeed()
    {
        if (_list == null) return 0;

        double height = _list.Bounds.Height;
        if (height <= EdgeBand * 2) return 0;

        if (_pointerY < EdgeBand)  return -Rate((EdgeBand - _pointerY) / EdgeBand);
        if (_pointerY > height - EdgeBand) return Rate((_pointerY - (height - EdgeBand)) / EdgeBand);

        return 0;

        static double Rate(double depth) =>
            RowsPerSecondAtTheBand +
            (RowsPerSecondAtTheEdge - RowsPerSecondAtTheBand) * Math.Clamp(depth, 0, 1);
    }

    /// <summary>Drops the held row into its slot and returns every container to its normal state.</summary>
    public void End()
    {
        StopScrolling();

        var dragged = _dragged != null ? ContainerOf(_dragged) : null;

        foreach (var container in _touched)
        {
            container.ZIndex = 0;
            if (ReferenceEquals(container, dragged))
            {
                // The one row that earns an animation on release: it is visibly off its slot, so
                // cutting it there would undo the illusion at the last moment.
                container.Transitions = SettleTransition();
            }
            else
            {
                container.Transitions = null;
            }
            container.RenderTransform = TransformOperations.Identity;
        }

        _touched.Clear();
        _dragged = null;
        _source = null;
        _list = null;
    }

    private int IndexOf(T item)
    {
        var items = _source?.Items;
        if (items == null) return -1;
        for (int i = 0; i < items.Count; i++)
            if (ReferenceEquals(items[i], item)) return i;
        return -1;
    }

    private ListBoxItem? ContainerOf(T item)
    {
        if (_list == null) return null;
        int index = IndexOf(item);
        return index < 0 ? null : _list.ContainerFromIndex(index) as ListBoxItem;
    }

    /// <summary>
    /// The row's slot in list coordinates, ignoring any transform currently applied to it.
    ///
    /// <see cref="Visual.Bounds"/> is the laid-out rectangle inside the items panel and so is not
    /// disturbed by the offsets this class applies — which matters, because the held row is always
    /// carrying one. Subtracting the scroll offset puts it in the same space as the pointer.
    /// </summary>
    private double LayoutTop(ListBoxItem container) =>
        container.Bounds.Y - (_list?.Scroll?.Offset.Y ?? 0);

    private static ITransform Translate(double y) => DragOffset.Translate(y);

    private static Transitions SettleTransition() => new()
    {
        new TransformOperationsTransition
        {
            Property = Visual.RenderTransformProperty,
            Duration = TimeSpan.FromMilliseconds(SettleMilliseconds),
            Easing   = new CubicEaseOut(),
        },
    };
}
