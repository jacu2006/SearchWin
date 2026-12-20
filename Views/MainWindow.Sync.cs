using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin;

public partial class MainWindow
{
    private void BtnSyncStatus_Click(object sender, RoutedEventArgs e)
    {
        if (SyncSettingsPanel.Visibility == Visibility.Visible)
        {
            SyncSettingsPanel.Visibility = Visibility.Collapsed;
            CollapseHoverSidebarIfNeeded();
            return;
        }

        if (!_isSidebarPinnedOpen)
        {
            ShowHoverSidebarOverlay(activate: true);
        }

        NewSpacePanel.Visibility = Visibility.Collapsed;
        SyncEnabledCheck.IsChecked = _syncConfig.Enabled;
        SyncDbUrlBox.Text = _syncConfig.DatabaseUrl;
        SyncTokenBox.Password = LocalStateService.GetDecryptedAuthToken(_syncConfig);
        SyncFeedbackText.Text = _syncConfig.LastSyncUtc > 0
            ? $"Última sync: {DateTimeOffset.FromUnixTimeMilliseconds(_syncConfig.LastSyncUtc).ToLocalTime():HH:mm:ss}"
            : "Sin sincronizar todavía";

        SyncSettingsPanel.Visibility = Visibility.Visible;
        SyncDbUrlBox.Focus();
    }

    private void BtnCloseSyncSettings_Click(object sender, RoutedEventArgs e)
    {
        SyncSettingsPanel.Visibility = Visibility.Collapsed;
        CollapseHoverSidebarIfNeeded();
    }

    private async void BtnSaveAndSync_Click(object sender, RoutedEventArgs e)
    {
        if (_isSyncing)
        {
            SyncFeedbackText.Text = "Espera a que termine la sincronización actual.";
            return;
        }
        if (SyncEnabledCheck.IsChecked == true && TursoSyncService.NormalizePipelineUrl(SyncDbUrlBox.Text).Length == 0)
        {
            SyncFeedbackText.Text = "Usa una URL HTTPS o libsql válida para Turso.";
            return;
        }
        _syncConfig.Enabled = SyncEnabledCheck.IsChecked == true;
        _syncConfig.DatabaseUrl = SyncDbUrlBox.Text.Trim();
        LocalStateService.SetAuthToken(_syncConfig, SyncTokenBox.Password);
        if (!_localStateService.SaveSyncConfig(_syncConfig))
        {
            _syncConfig.Enabled = false;
            SyncFeedbackText.Text = "No se pudo guardar la configuración de Turso.";
            UpdateSyncStatusBadge();
            return;
        }

        UpdateSyncStatusBadge();

        if (!_syncConfig.Enabled)
        {
            SyncFeedbackText.Text = "Sincronización desactivada.";
            return;
        }

        await RunTursoSyncAsync();
    }

    private async Task RunTursoSyncAsync()
    {
        if (_isSyncing || !_syncConfig.Enabled)
            return;

        string token = LocalStateService.GetDecryptedAuthToken(_syncConfig);
        if (string.IsNullOrWhiteSpace(_syncConfig.DatabaseUrl) || string.IsNullOrWhiteSpace(token))
        {
            SyncFeedbackText.Text = "Completa la URL y el token de Turso.";
            UpdateSyncStatusBadge("Sync: Config", "#F59E0B");
            return;
        }

        _isSyncing = true;
        UpdateSyncStatusBadge("Sync...", "#60A5FA");
        SyncFeedbackText.Text = "Sincronizando con Turso...";

        try
        {
            var localSnapshot = BuildLocalAppState();
            // Registrar el envío antes de esperar la red para conservar los cierres concurrentes.
            foreach (var space in localSnapshot.Spaces)
            {
                foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
                {
                    if (!tab.IsNewTabPage) _session.KnownSyncTabs.Add(tab.Id);
                }
            }
            var displayedTabs = _session.RemoteDeviceTabs.ToArray();
            var result = await Task.Run(() => _tursoSyncService.SyncAsync(_syncConfig, token, localSnapshot, displayedTabs: displayedTabs));

            if (_closing) return;
            if (result.Success)
            {
                await ApplySyncPullResultAsync(result);
                if (_closing) return;
                // El snapshot conserva las referencias originales. Los cierres posteriores quedan pendientes.
                result.AcknowledgeDeletes(localSnapshot, _session.DeletedSpaces, _session.DeletedTabs);

                _syncConfig.LastSyncUtc = result.SyncedAtMs;
                bool changed = localSnapshot.DeletedTabs.Count > 0 || localSnapshot.DeletedSpaces.Count > 0 ||
                    result.DeletedSpaces.Count > 0 || result.DeletedTabs.Count > 0 ||
                    result.RemoteSpaces.Count > 0 || result.RemotePinnedTabs.Count > 0 ||
                    localSnapshot.Spaces.Any(s => s.PinnedTabs.Any(t => result.UnpinnedTabs.ContainsKey(t.Id)));
                bool savedConfig = await Task.Run(() => _localStateService.SaveSyncConfig(_syncConfig));
                if (_closing) return;
                bool savedState = !changed || await SaveLocalStateAsync();
                if (_closing) return;
                if (!savedConfig || !savedState)
                {
                    SyncFeedbackText.Text = "Turso actualizado, pero falló el guardado local.";
                    UpdateSyncStatusBadge("Sync: Error", "#F87171");
                    return;
                }

                if (result.HasDeleteConflicts)
                {
                    SyncFeedbackText.Text = "Turso conserva una versión más reciente. Hay cierres pendientes.";
                    UpdateSyncStatusBadge("Sync: Conflicto", "#F59E0B");
                    return;
                }

                string timeText = DateTimeOffset.FromUnixTimeMilliseconds(result.SyncedAtMs).ToLocalTime().ToString("HH:mm:ss");
                SyncFeedbackText.Text = $"Sincronizado a las {timeText}";
                UpdateSyncStatusBadge("Sync: ON", "#34D399");
            }
            else
            {
                SyncFeedbackText.Text = result.Message;
                UpdateSyncStatusBadge("Sync: Error", "#F87171");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError("Error de sincronización: {0}", ex.GetType().Name);
            SyncFeedbackText.Text = "No se pudo completar la sincronización.";
            UpdateSyncStatusBadge("Sync: Error", "#F87171");
        }
        finally
        {
            _isSyncing = false;
        }
    }

    private async Task ApplySyncPullResultAsync(SyncResult result)
    {
        _merger.Apply(result, _appSettings);
        if (_activeTab != null && !_activeSpace.Tabs.Contains(_activeTab) && !_activeSpace.PinnedTabs.Contains(_activeTab))
            _activeTab = null;
        SpaceHeaderText.Text = _activeSpace.Name;
        SpaceIsolationText.Text = $"· {_activeSpace.IsolationLabel}";
        RemoteTabsSection.Visibility = _session.RemoteDeviceTabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateMiniPlayer();
        if (_session.Spaces.Count == 0)
            _session.Spaces.Add(new BrowserSpace(Guid.NewGuid().ToString("N"), "General", "G", false));
        if (!_session.Spaces.Contains(_activeSpace) || _activeTab == null)
            await SwitchSpaceAsync(_session.Spaces.Contains(_activeSpace) ? _activeSpace : _session.Spaces[0]);
        else if (!_activeTab.IsNewTabPage && _activeTab.WebView == null)
            await ActivateTabAsync(_activeTab);
    }

    private async void RemoteTabItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RemoteDeviceTab remoteTab) return;
        var targetSpace = _session.Spaces.FirstOrDefault(s => s.Id == remoteTab.SpaceId) ?? _activeSpace;
        if (targetSpace != _activeSpace)
            await SwitchSpaceAsync(targetSpace);

        await CreateAndActivateTabAsync(targetSpace, remoteTab.Url);
    }

    private void UpdateSyncStatusBadge(string? label = null, string? hexColor = null)
    {
        if (label != null && hexColor != null)
        {
            BtnSyncStatus.Content = label;
            BtnSyncStatus.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hexColor));
            return;
        }

        if (_syncConfig.Enabled)
        {
            BtnSyncStatus.Content = "Sync: ON";
            BtnSyncStatus.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34D399"));
        }
        else
        {
            BtnSyncStatus.Content = "Sync: OFF";
            BtnSyncStatus.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#C4C4CE"));
        }
    }

    private void InvalidateProfile(BrowserSpace space)
    {
        _activeGlanceWindow?.Close();
        _profiles.Forget(space);
    }
}
