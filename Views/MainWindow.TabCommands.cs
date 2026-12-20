using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin;

public partial class MainWindow
{
    // Estado para Drag & Drop de pestañas
    private Point _tabDragStartPoint;
    private BrowserTab? _tabDragCandidate;
    private bool _isDraggingTab;

    private void TabItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject))
        {
            _tabDragCandidate = null;
            return;
        }

        if ((sender as FrameworkElement)?.DataContext is BrowserTab tab)
        {
            _tabDragStartPoint = e.GetPosition(this);
            _tabDragCandidate = tab;
            _isDraggingTab = false;
        }
    }

    private void TabItem_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _tabDragCandidate == null || _isDraggingTab)
            return;

        Point currentPos = e.GetPosition(this);
        Vector diff = currentPos - _tabDragStartPoint;

        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _isDraggingTab = true;
        var tabToDrag = _tabDragCandidate;
        _tabDragCandidate = null;

        ShowPinDropZoneHint(true);
        try
        {
            if (sender is DependencyObject dragSource)
            {
                DragDrop.DoDragDrop(dragSource, new DataObject(typeof(BrowserTab), tabToDrag), DragDropEffects.Move);
            }
        }
        finally
        {
            _isDraggingTab = false;
            ShowPinDropZoneHint(false);
        }
    }

    private async void TabItem_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingTab || IsInsideButton(e.OriginalSource as DependencyObject))
            return;

        _tabDragCandidate = null;
        if ((sender as FrameworkElement)?.DataContext is BrowserTab tab)
            await ActivateTabAsync(tab);
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is Button)
                return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private void ShowPinDropZoneHint(bool show)
    {
        if (show)
        {
            PinnedDropZone.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3F3F46"));
            PinnedDropZone.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#18181D"));
            PinnedDropHint.Visibility = _activeSpace.PinnedTabs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            PinnedDropZone.BorderBrush = Brushes.Transparent;
            PinnedDropZone.Background = Brushes.Transparent;
            PinnedDropHint.Visibility = Visibility.Collapsed;
        }
    }

    private void PinnedDropZone_DragEnter(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(BrowserTab))) return;
        PinnedDropZone.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#60A5FA"));
    }

    private void PinnedDropZone_DragLeave(object sender, DragEventArgs e)
    {
        if (_isDraggingTab)
            PinnedDropZone.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3F3F46"));
    }

    private void TabDropZone_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(BrowserTab)))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private void PinnedDropZone_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(BrowserTab)) is not BrowserTab draggedTab) return;
        e.Handled = true;
        MoveTabToCollection(draggedTab, toPinned: true, insertIndex: _activeSpace.PinnedTabs.Count);
    }

    private void PinnedTabItem_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(BrowserTab)) is not BrowserTab draggedTab) return;
        if ((sender as FrameworkElement)?.DataContext is not BrowserTab targetTab || draggedTab == targetTab) return;

        e.Handled = true;
        int targetIndex = _activeSpace.PinnedTabs.IndexOf(targetTab);
        if (targetIndex >= 0)
            MoveTabToCollection(draggedTab, toPinned: true, insertIndex: targetIndex);
    }

    private void RegularTabItem_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(BrowserTab)) is not BrowserTab draggedTab) return;
        if ((sender as FrameworkElement)?.DataContext is not BrowserTab targetTab || draggedTab == targetTab) return;

        e.Handled = true;
        int targetIndex = _activeSpace.Tabs.IndexOf(targetTab);
        if (targetIndex >= 0)
            MoveTabToCollection(draggedTab, toPinned: false, insertIndex: targetIndex);
    }

    private void TabsDropZone_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(BrowserTab)) is not BrowserTab draggedTab) return;
        e.Handled = true;
        MoveTabToCollection(draggedTab, toPinned: false, insertIndex: _activeSpace.Tabs.Count);
    }

    private void MoveTabToCollection(BrowserTab tab, bool toPinned, int insertIndex)
    {
        if (BrowserSession.MoveTab(_activeSpace, tab, toPinned, insertIndex))
            ScheduleStateSave();
    }

    private async void BtnNewTab_Click(object sender, RoutedEventArgs e)
    {
        await CreateAndActivateTabAsync(_activeSpace);
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab?.WebView?.CanGoBack == true) _activeTab.WebView.GoBack();
    }

    private void BtnForward_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab?.WebView?.CanGoForward == true) _activeTab.WebView.GoForward();
    }

    private void BtnReload_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab is { IsNewTabPage: false, WebView: not null })
            _activeTab.WebView.Reload();
    }

    private async void BtnCloseTabInline_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is BrowserTab tab)
            await CloseOrSleepTabAsync(tab, forceClose: true);
    }

    private void MenuTogglePin_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BrowserTab tab) return;

        var ownerSpace = _session.Spaces.FirstOrDefault(s => s.Id == tab.SpaceId) ?? _activeSpace;
        if (BrowserSession.MoveTab(ownerSpace, tab, !tab.IsPinned, tab.IsPinned ? 0 : ownerSpace.PinnedTabs.Count))
            ScheduleStateSave();
    }

    private async void MenuSleepTab_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab tab)
            await SleepTabAsync(tab);
    }

    private async void MenuForceCloseTab_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab tab)
            await CloseOrSleepTabAsync(tab, forceClose: true);
    }

    private async void SpaceItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserSpace space)
            await SwitchSpaceAsync(space);
    }

    private void BtnShowNewSpace_Click(object sender, RoutedEventArgs e)
    {
        if (_sidebarOverlayWindow?.IsVisible == true && !_sidebarOverlayWindow.IsActive)
            _sidebarOverlayWindow.Activate();

        NewSpaceNameBox.Text = string.Empty;
        NewSpacePanel.Visibility = Visibility.Visible;
        NewSpaceNameBox.Focus();
    }

    private void BtnCancelNewSpace_Click(object sender, RoutedEventArgs e)
    {
        NewSpacePanel.Visibility = Visibility.Collapsed;
        CollapseHoverSidebarIfNeeded();
    }

    private async void BtnConfirmNewSpace_Click(object sender, RoutedEventArgs e)
    {
        string name = NewSpaceNameBox.Text.Trim();
        if (string.IsNullOrEmpty(name)) return;

        string icon = char.ToUpperInvariant(name[0]).ToString();
        bool isolated = NewSpaceIsolatedCheck.IsChecked == true;
        var newSpace = new BrowserSpace(Guid.NewGuid().ToString("N"), name, icon, isolated, _session.Spaces.Count);

        _session.Spaces.Add(newSpace);
        _session.ReindexSpaceSortOrders();
        NewSpacePanel.Visibility = Visibility.Collapsed;
        ScheduleStateSave();
        await SwitchSpaceAsync(newSpace);
    }
}
