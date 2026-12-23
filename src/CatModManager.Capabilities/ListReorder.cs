using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace CatModManager.Capabilities;

/// <summary>
/// Gives a <see cref="ListBox"/> drag-to-reorder. The list keeps its own items, template and
/// selection; this only adds the gesture, the animation that goes with it, and the class "dragging"
/// on the container of the row being held.
/// </summary>
public static class ListReorder
{
    /// <summary>
    /// Arms <paramref name="list"/> for dragging.
    ///
    /// The source is resolved on every event rather than handed over once: a list is usually wired
    /// up before its view model exists, and a data context that changes later must be followed.
    /// </summary>
    public static void Attach<T>(ListBox list, Func<IReorderSource<T>?> source) where T : class
        => new Session<T>(list, source).Arm();

    /// <summary>
    /// How far the pointer must travel before a press becomes a drag. Without a threshold every
    /// click on a row would begin a drag and selection would stop working.
    /// </summary>
    private const double DragThreshold = 4;

    private sealed class Session<T> where T : class
    {
        private readonly ListBox                 _list;
        private readonly Func<IReorderSource<T>?> _source;
        private readonly DragReorderAnimator<T>  _animator = new();

        /// <summary>The dragged row, carried in process: it never leaves the app, so it needs no
        /// serialisation and no other application can read it.</summary>
        private static readonly DataFormat<T> RowFormat =
            DataFormat.CreateInProcessFormat<T>("CmmReorderRow");

        private Point _startPoint;
        private T?    _candidate;

        /// <summary>
        /// The press that may become a drag. Kept because the drag starts on a later move — a press
        /// is not a drag until the pointer has travelled — and DoDragDropAsync wants the press.
        /// </summary>
        private PointerPressedEventArgs? _pressed;

        public Session(ListBox list, Func<IReorderSource<T>?> source)
        {
            _list   = list;
            _source = source;
        }

        public void Arm()
        {
            // Tunnelling, rather than plain event handlers. ListBoxItem handles the bubbling
            // PointerPressed to update selection and marks it handled, so a bubbling handler on the
            // ListBox is never reached. Tunnelling sees the event on the way down.
            _list.AddHandler(InputElement.PointerPressedEvent,  OnPointerPressed,  RoutingStrategies.Tunnel);
            _list.AddHandler(InputElement.PointerMovedEvent,    OnPointerMoved,    RoutingStrategies.Tunnel);
            _list.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Tunnel);

            DragDrop.SetAllowDrop(_list, true);
            _list.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            _list.AddHandler(DragDrop.DropEvent,     OnDrop);

            _list.ContainerPrepared += (_, e) => Mark(e.Container, e.Index);
        }

        private IReorderSource<T>? Armed => _source() is { CanReorder: true } s ? s : null;

        private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            _candidate = null;

            if (Armed == null) return;
            if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed) return;

            var origin = e.Source as Visual;
            while (origin != null)
            {
                if (origin is CheckBox) return;
                if (origin is ListBoxItem) break;
                origin = origin.GetVisualParent();
            }

            _startPoint = e.GetPosition(_list);

            // Only remember what could be dragged. Starting the drag here would swallow the click
            // and make rows unselectable.
            if (RowAt(_startPoint) is { } row)
            {
                _candidate = row;
                _pressed   = e;
            }
        }

        private void OnPointerMoved(object? sender, PointerEventArgs e)
        {
            if (_candidate is not { } row) return;
            if (Armed is not { } source) return;

            if (!e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed)
            {
                _candidate = null;
                return;
            }

            var current = e.GetPosition(_list);
            if (Math.Abs(current.X - _startPoint.X) < DragThreshold &&
                Math.Abs(current.Y - _startPoint.Y) < DragThreshold)
                return;

            _candidate = null;
            if (_pressed is not { } pressed) return;

            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(RowFormat, row));

            source.Begin(row);
            MarkHeld(row);
            _animator.Begin(_list, source, row, current.Y);

            // The task completes when the drag does — however it ends, including a cancel or a drop
            // outside the list — so this is the one place that has to clean up after it.
            _ = DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Move)
                        .ContinueWith(_ => Dispatcher.UIThread.Post(EndDrag));
        }

        private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            _candidate = null;
            _pressed   = null;
        }

        private void OnDragOver(object? sender, DragEventArgs e)
        {
            if (Armed == null || !e.DataTransfer.Contains(RowFormat))
            {
                e.DragEffects = DragDropEffects.None;
                return;
            }

            e.DragEffects = DragDropEffects.Move;

            _animator.Update(e.GetPosition(_list).Y);
        }

        private void OnDrop(object? sender, DragEventArgs e)
        {
            if (Armed != null) _animator.Update(e.GetPosition(_list).Y);

            EndDrag();
        }

        private void EndDrag()
        {
            // Clear the transforms before the source settles the list: End reapplies whatever filter
            // and sort the list has, which can rebuild containers out from under an animation in
            // flight.
            _animator.End();
            _source()?.End();
            MarkHeld(null);
        }

        private T? _held;

        /// <summary>Gives the held row's container the "dragging" class, and takes it off every other.</summary>
        private void MarkHeld(T? row)
        {
            _held = row;
            foreach (var container in _list.GetRealizedContainers())
                Mark(container, _list.IndexFromContainer(container));
        }

        private void Mark(Control container, int index) =>
            container.Classes.Set("dragging", _held != null && index >= 0 && index < _list.ItemCount
                                              && ReferenceEquals(_list.Items[index], _held));

        private T? RowAt(Point point)
        {
            var hit = _list.InputHitTest(point) as Visual;
            while (hit != null && hit is not ListBoxItem) hit = hit.GetVisualParent();

            if (hit is not ListBoxItem container) return null;

            int index = _list.IndexFromContainer(container);
            var items = _source()?.Items;

            return items != null && index >= 0 && index < items.Count ? items[index] : null;
        }
    }
}
