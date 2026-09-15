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

        private double RowHeight =>
            (List.ContainerFromIndex(0) as ListBoxItem)?.Bounds.Height
            ?? throw new Xunit.Sdk.XunitException("The list laid out no rows to measure.");
    }

    private static Harness Shown(params string[] names)
    {
        var list    = new ListBox();
        var harness = new Harness { List = list };

        foreach (var name in names) harness.Rows.Add(new Row(name));
        list.ItemsSource = harness.Rows;

        // Taller than the rows need: a row still virtualised away has no position to compare
        // against, and every row has to be measurable.
        var window = new Window { Content = list, Width = 200, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        return harness;
    }
}
