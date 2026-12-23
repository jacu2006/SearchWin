using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SearchWin.Models;

namespace SearchWin;

public partial class MainWindow
{
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl) && !e.IsRepeat)
        {
            if ((Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Alt)) == 0 && !_ctrlHoldTimer.IsEnabled)
                _ctrlHoldTimer.Start();
            return;
        }

        if (e.Key != Key.LeftCtrl && e.Key != Key.RightCtrl)
        {
            ClearShortcutBadges();
        }

        HandleShortcut(e);
    }

    private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl ||
            (Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            ClearShortcutBadges();
        }
    }

    private void HandleShortcut(KeyEventArgs e) =>
        _ = ObserveAsync(HandleShortcutAsync(e), "Atajo de teclado");

    private async Task HandleShortcutAsync(KeyEventArgs e)
    {
        if (e.Handled) return;

        if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl)
        {
            if (!e.IsRepeat && (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Alt)) == 0 && !_ctrlHoldTimer.IsEnabled)
                _ctrlHoldTimer.Start();
            return;
        }

        ClearShortcutBadges();

        var modifiers = Keyboard.Modifiers;
        bool ctrl = (modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        bool shift = (modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
        bool alt = (modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;

        if (modifiers == ModifierKeys.Shift && e.Key == Key.Escape)
        {
            e.Handled = true;
            ShowTasks();
            return;
        }

        if (_fullView != null)
        {
            if (e.Key is Key.Escape or Key.F11)
            {
                e.Handled = true;
                LeaveFullScreen();
            }
            return;
        }

        if (!ctrl)
        {
            if (!alt && e.Key == Key.F5 && _activeTab is { IsNewTabPage: false, WebView: not null })
            {
                _activeTab.WebView.Reload();
                e.Handled = true;
            }
            return;
        }

        // Atajos Ctrl + Alt + ...
        if (alt && !shift)
        {
            if (e.Key == Key.S)
            {
                e.Handled = true;
                if (_splitTab != null)
                {
                    CloseSplitView();
                }
                else if (_activeTab != null)
                {
                    var candidate = _activeSpace.Tabs.FirstOrDefault(t => t != _activeTab)
                                    ?? _activeSpace.PinnedTabs.FirstOrDefault(t => t != _activeTab);
                    if (candidate != null)
                        await OpenInSplitViewAsync(candidate);
                }
                return;
            }

            if (e.Key == Key.A)
            {
                e.Handled = true;
                await ToggleAiPanelAsync();
                return;
            }

            return;
        }

        if (alt) return;

        switch (e.Key)
        {
            case Key.Tab:
                e.Handled = true;
                await CycleActiveTabAsync(reverse: shift);
                break;

            case Key.OemComma when !shift:
                e.Handled = true;
                OpenSettingsWindow();
                break;

            case Key.T when !shift:
                e.Handled = true;
                await CreateAndActivateTabAsync(_activeSpace);
                break;

            case Key.T when shift:
                e.Handled = true;
                await ReopenLastClosedTabAsync();
                break;

            case Key.W when !shift:
                e.Handled = true;
                if (_activeTab != null)
                    await CloseOrSleepTabAsync(_activeTab);
                break;

            case Key.L when !shift:
                e.Handled = true;
                FocusUrlBar();
                break;

            case Key.S when !shift:
                e.Handled = true;
                ToggleSidebarPinned();
                break;

            case Key.R when !shift:
                e.Handled = true;
                if (_activeTab is { IsNewTabPage: false, WebView: not null })
                    _activeTab.WebView.Reload();
                break;

            case Key.R when shift:
                e.Handled = true;
                await ToggleReaderModeAsync();
                break;

            case Key.H when shift:
                e.Handled = true;
                await StartHideAnythingPickerAsync();
                break;

            case Key.P when shift:
                e.Handled = true;
                await TogglePictureInPictureAsync();
                break;

            case Key.D when shift:
                e.Handled = true;
                await ToggleForceDarkForTabAsync(_activeTab);
                break;

            case >= Key.D1 and <= Key.D9:
                int index = e.Key - Key.D1;
                if (shift)
                {
                    if (index < _session.Spaces.Count)
                    {
                        e.Handled = true;
                        await SwitchSpaceAsync(_session.Spaces[index]);
                    }
                }
                else
                {
                    var orderedTabs = _activeSpace.PinnedTabs.Concat(_activeSpace.Tabs).ToList();
                    if (orderedTabs.Count > 0)
                    {
                        BrowserTab? targetTab = (e.Key == Key.D9 && orderedTabs.Count > 9)
                            ? orderedTabs[^1]
                            : (index < orderedTabs.Count ? orderedTabs[index] : null);

                        if (targetTab != null)
                        {
                            e.Handled = true;
                            await ActivateTabAsync(targetTab);
                        }
                    }
                }
                break;
        }
    }

    private void FocusUrlBar()
    {
        if (!_isSidebarPinnedOpen)
        {
            ShowHoverSidebarOverlay(activate: true);
        }

        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            UrlBox.Focus();
            UrlBox.SelectAll();
        });
    }

    private void UrlBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => UrlBox.SelectAll();

    private void UrlBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_sidebarOverlayWindow?.IsVisible == true && !_sidebarOverlayWindow.IsActive)
            _sidebarOverlayWindow.Activate();

        if (!UrlBox.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            UrlBox.Focus();
        }
    }

    private async void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await NavigateActiveTabAsync(UrlBox.Text);
    }

    private void NewTabSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        NewTabPlaceholder.Visibility = string.IsNullOrEmpty(NewTabSearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void NewTabSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await NavigateActiveTabAsync(NewTabSearchBox.Text);
    }

    private void ShowNumericShortcutBadges()
    {
        if (_activeSpace == null) return;
        _showShortcutBadges = true;

        var ordered = _activeSpace.PinnedTabs.Concat(_activeSpace.Tabs).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            ordered[i].ShortcutIndexBadge = i < 9 ? (i + 1).ToString() : string.Empty;
        }
    }

    private void ClearShortcutBadges()
    {
        _ctrlHoldTimer.Stop();
        if (!_showShortcutBadges) return;
        _showShortcutBadges = false;

        foreach (var space in _session.Spaces)
        {
            foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
            {
                tab.ShortcutIndexBadge = string.Empty;
            }
        }
    }
}
