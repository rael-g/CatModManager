using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CatModManager.Capabilities;
using Xunit;

namespace CatModManager.Tests.Ui;

/// <summary>
/// The drag reorder as both lists now get it: the list is reordered as the held row passes each
/// neighbour, rather than once on release.
///
/// Pointer positions are expressed in row heights, measured from the list after it has laid out.
/// Naming a height here instead would test the theme, and would go stale the moment it changed.
/// </summary>
public class ListReorderTests
{
    [AvaloniaFact]
    public void DraggingARowDownwardsMovesItPastEachNeighbourItCrosses()
    {
        var list = Shown("a", "b", "c");

        list.Drag(held: "a", toRow: 2);

        Assert.Equal(["b", "c", "a"], list.Order);
    }

    [AvaloniaFact]
    public void DraggingARowUpwardsMovesItTheOtherWay()
    {
        var list = Shown("a", "b", "c");

        list.Drag(held: "c", toRow: 0);

        Assert.Equal(["c", "a", "b"], list.Order);
    }

    [AvaloniaFact]
    public void ARowReleasedWhereItStartedIsNotMovedAtAll()
    {
        var list = Shown("a", "b", "c");

        list.Drag(held: "b", toRow: 1);

        Assert.Equal(["a", "b", "c"], list.Order);
    }

    /// <summary>
    /// A drag that crosses several rows between two pointer events still lands where the pointer is.
    /// Swapping once per event would leave the row trailing the cursor and never catching up.
    /// </summary>
    [AvaloniaFact]
    public void OnePointerEventCanCrossSeveralRows()
    {
        var list = Shown("a", "b", "c", "d", "e");

        list.Drag(held: "a", toRow: 4);

        Assert.Equal(["b", "c", "d", "e", "a"], list.Order);
    }

    /// <summary>
    /// With more rows than fit, the reach of a drag used to be whatever was on screen when it began:
    /// holding the row against the bottom edge did nothing, so moving a mod from the end of a long
    /// load order to the front meant a sequence of short drags, one viewport at a time.
    /// </summary>
    [AvaloniaFact]
    public void HoldingARowAgainstTheBottomEdgeCarriesItPastTheRowsThatWereOffScreen()
    {
        var list = Shown(Enumerable.Range(0, 40).Select(i => $"r{i:00}").ToArray(), height: 200);

        int crossed = list.DragToEdge(held: "r00", bottom: true);

        Assert.True(crossed > 10, $"The drag only crossed {crossed} rows — no further than the viewport.");
        Assert.Equal("r00", list.Order.Last());
    }

    /// <summary>The same against the top edge, which is the direction that actually gets used.</summary>
    [AvaloniaFact]
    public void HoldingARowAgainstTheTopEdgeCarriesItBackToTheFront()
    {
        var list = Shown(Enumerable.Range(0, 40).Select(i => $"r{i:00}").ToArray(), height: 200);
        list.ScrollToEnd();

        list.DragToEdge(held: "r39", bottom: false);

        Assert.Equal("r39", list.Order.First());
    }

    /// <summary>A drag that never reaches an edge must not scroll, or the list wanders under the pointer.</summary>
    [AvaloniaFact]
    public void ADragInTheMiddleOfTheListDoesNotScrollAtAll()
    {
        var list = Shown(Enumerable.Range(0, 40).Select(i => $"r{i:00}").ToArray(), height: 200);

        Assert.False(list.StepWhileHolding(held: "r00", pointerY: 100));
    }

    private sealed record Row(string Name);

    private sealed class Harness : IReorderSource<Row>
    {
        public ObservableCollection<Row> Rows { get; } = new();
        public required ListBox List { get; init; }

        public bool CanReorder => true;
        public IReadOnlyList<Row> Items => Rows;

        public void Begin(Row held) { }
        public void End() { }

        public void MovePast(Row held, Row displaced)
        {
            int from = Rows.IndexOf(held);
            int to   = Rows.IndexOf(displaced);
            if (from < 0 || to < 0 || from == to) return;
            Rows.Move(from, to);
        }

        public IEnumerable<string> Order => Rows.Select(r => r.Name);

        /// <summary>
        /// Picks up <paramref name="held"/> from the middle of its row and carries it to the middle
        /// of row <paramref name="toRow"/>.
        ///
        /// A pixel past the middle, because a swap needs the held row's centre to be strictly beyond
        /// the neighbour's midpoint — and carrying a row from one middle to another lands exactly on
        /// that boundary. Which way a tie falls is not what these tests are about.
        /// </summary>
        public void Drag(string held, int toRow)
        {
            var    row    = Rows.Single(r => r.Name == held);
            int    from   = Rows.IndexOf(row);
            double height = RowHeight;
            double nudge  = from < toRow ? 1 : -1;

            var animator = new DragReorderAnimator<Row>();
            animator.Begin(List, this, row, pointerY: height * (from + 0.5));
            animator.Update(pointerY: height * (toRow + 0.5) + nudge);
            animator.End();
        }

        /// <summary>
        /// Picks up <paramref name="held"/> and holds it against one edge until the list has nothing
        /// left to scroll, stepping the scroll by hand so the test does not depend on the clock.
        /// </summary>
        /// <returns>How many rows the held one crossed.</returns>
        public int DragToEdge(string held, bool bottom)
        {
            var row   = Rows.Single(r => r.Name == held);
            int from  = Rows.IndexOf(row);
            double y  = bottom ? List.Bounds.Height - 1 : 1;

            var animator = new DragReorderAnimator<Row>();
            animator.Begin(List, this, row, pointerY: CentreOf(row));
            animator.Update(pointerY: y);

            for (int guard = 0; guard < 500 && animator.ScrollStep(); guard++) { }

            animator.End();
            return Math.Abs(Rows.IndexOf(row) - from);
        }

        /// <summary>Whether the list scrolls with the pointer where it is.</summary>
        public bool StepWhileHolding(string held, double pointerY)
        {
            var animator = new DragReorderAnimator<Row>();
            var row = Rows.Single(r => r.Name == held);
            animator.Begin(List, this, row, pointerY: CentreOf(row));
            animator.Update(pointerY);

            bool scrolled = animator.ScrollStep();
            animator.End();
            return scrolled;
        }

        /// <summary>Where the row sits on screen. Row zero is no use here: it may be scrolled away.</summary>
        private double CentreOf(Row row)
        {
            var container = List.ContainerFromIndex(Rows.IndexOf(row)) as ListBoxItem
                ?? throw new Xunit.Sdk.XunitException($"'{row.Name}' has no container to measure.");

            return container.Bounds.Y - List.Scroll!.Offset.Y + container.Bounds.Height / 2;
        }

        public void ScrollToEnd()
        {
            List.Scroll!.Offset = List.Scroll.Offset.WithY(
                List.Scroll.Extent.Height - List.Scroll.Viewport.Height);
            List.UpdateLayout();
        }

        private double RowHeight =>
            (List.ContainerFromIndex(0) as ListBoxItem)?.Bounds.Height
            ?? throw new Xunit.Sdk.XunitException("The list laid out no rows to measure.");
    }

    private static Harness Shown(params string[] names) => Shown(names, 600);

    /// <param name="height">
    /// The window's, and so the list's. Smaller than the rows need is the case the edge scroll
    /// exists for.
    /// </param>
    private static Harness Shown(string[] names, double height)
    {
        var list    = new ListBox();
        var harness = new Harness { List = list };

        foreach (var name in names) harness.Rows.Add(new Row(name));
        list.ItemsSource = harness.Rows;

        var window = new Window { Content = list, Width = 200, Height = height };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        return harness;
    }
}
