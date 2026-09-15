using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CatModManager.Ui.ViewModels;

namespace CatModManager.Ui.Views.Inspector;

public partial class LogTabView : UserControl
{
    public LogTabView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainWindowViewModel vm) FollowTheTail(vm);
        };
    }

    /// <summary>
    /// Keeps the list on the newest line, unless the user has scrolled away from the bottom. The
    /// position is read before the row is added, while the extent still describes what was on screen
    /// when they stopped scrolling.
    /// </summary>
    private void FollowTheTail(MainWindowViewModel vm)
    {
        vm.LogTab.Displayed.CollectionChanged += (_, e) =>
        {
            if (e.Action != NotifyCollectionChangedAction.Add &&
                e.Action != NotifyCollectionChangedAction.Reset) return;

            var scroll = LogList.FindDescendantOfType<ScrollViewer>();
            if (scroll != null && scroll.Offset.Y < scroll.Extent.Height - scroll.Viewport.Height - 1)
                return;

            Dispatcher.UIThread.Post(
                () => LogList.FindDescendantOfType<ScrollViewer>()?.ScrollToEnd(),
                DispatcherPriority.Background);
        };
    }
}
