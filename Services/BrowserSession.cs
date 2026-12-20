using System.Collections.ObjectModel;
using SearchWin.Models;

namespace SearchWin.Services;

internal sealed class BrowserSession
{
    internal sealed record ClosedTabEntry(string SpaceId, string Url, bool IsPinned);

    internal ObservableCollection<BrowserSpace> Spaces { get; } = new();
    internal ObservableCollection<RemoteDeviceTab> RemoteDeviceTabs { get; } = new();
    internal List<DeletedEntityRecord> DeletedSpaces { get; } = new();
    internal List<DeletedEntityRecord> DeletedTabs { get; } = new();
    internal HashSet<string> KnownSyncTabs { get; } = new();
    internal Dictionary<string, List<string>> HiddenSelectorsByHost { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<string> ForcedDarkHosts { get; } = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<ClosedTabEntry> _closedTabsHistory = new();

    internal void RecordClose(BrowserTab tab)
    {
        if (!tab.IsNewTabPage && !string.IsNullOrWhiteSpace(tab.Url))
        {
            _closedTabsHistory.Add(new ClosedTabEntry(tab.SpaceId, tab.Url, tab.IsPinned));
            if (_closedTabsHistory.Count > 50) _closedTabsHistory.RemoveAt(0);
            if (KnownSyncTabs.Remove(tab.Id))
            {
                DeletedTabs.Add(new DeletedEntityRecord
                {
                    Id = tab.Id,
                    DeletedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });
            }
        }
    }

    internal ClosedTabEntry? PopClosedTab()
    {
        if (_closedTabsHistory.Count == 0) return null;
        var entry = _closedTabsHistory[^1];
        _closedTabsHistory.RemoveAt(_closedTabsHistory.Count - 1);
        return entry;
    }

    internal void ReindexSpaceSortOrders()
    {
        for (int i = 0; i < Spaces.Count; i++)
            Spaces[i].SortOrder = i;
    }

    internal static void ReindexSortOrders(BrowserSpace space)
    {
        for (int i = 0; i < space.PinnedTabs.Count; i++)
            space.PinnedTabs[i].SortOrder = i;

        for (int i = 0; i < space.Tabs.Count; i++)
            space.Tabs[i].SortOrder = i;
    }

    internal static bool MoveTab(BrowserSpace space, BrowserTab tab, bool toPinned, int insertIndex)
    {
        var sourceCollection = tab.IsPinned ? space.PinnedTabs : space.Tabs;
        var targetCollection = toPinned ? space.PinnedTabs : space.Tabs;

        int oldIndex = sourceCollection.IndexOf(tab);
        if (oldIndex < 0) return false;

        if (sourceCollection == targetCollection)
        {
            int clampedTarget = Math.Clamp(insertIndex, 0, targetCollection.Count - 1);
            if (oldIndex != clampedTarget)
            {
                targetCollection.Move(oldIndex, clampedTarget);
                ReindexSortOrders(space);
                tab.Touch();
                return true;
            }
            return false;
        }

        sourceCollection.RemoveAt(oldIndex);
        tab.IsPinned = toPinned;
        int clampedInsert = Math.Clamp(insertIndex, 0, targetCollection.Count);
        targetCollection.Insert(clampedInsert, tab);
        ReindexSortOrders(space);
        tab.Touch();
        return true;
    }

    internal static BrowserTab AddTab(BrowserSpace space, AppSettings settings, string? initialUrl = null, bool isPinned = false)
    {
        bool isNewTab = string.IsNullOrWhiteSpace(initialUrl);
        string? cleanInitialUrl = isNewTab ? null : AdBlockService.StripTrackingParameters(initialUrl!);

        var tab = new BrowserTab
        {
            SpaceId = space.Id,
            Url = cleanInitialUrl ?? string.Empty,
            Title = isNewTab ? "Nueva pestaña" : "Cargando...",
            IsPinned = isPinned,
            IsNewTabPage = isNewTab,
            UseFavicon = string.Equals(settings.TabIconMode, "Favicons", StringComparison.OrdinalIgnoreCase)
        };

        if (isPinned)
            space.PinnedTabs.Add(tab);
        else
            space.Tabs.Add(tab);

        ReindexSortOrders(space);
        return tab;
    }

    internal BrowserSpace CreateDefaultSpaces()
    {
        var general = new BrowserSpace("general", "General", "G", isIsolated: false);
        Spaces.Add(general);
        Spaces.Add(new BrowserSpace("trabajo", "Trabajo", "T", isIsolated: true, sortOrder: 1));
        return general;
    }

    internal BrowserSpace Restore(LocalAppState savedState, AppSettings settings)
    {
        DeletedSpaces.AddRange(savedState.DeletedSpaces);
        DeletedTabs.AddRange(savedState.DeletedTabs.OrderByDescending(d => d.DeletedAt).DistinctBy(d => d.Id));

        foreach (var kv in savedState.HiddenSelectorsByHost)
        {
            if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value.Count > 0)
                HiddenSelectorsByHost[kv.Key.Contains("://") ? kv.Key : "https://" + kv.Key] =
                    kv.Value.Where(PageScripts.IsSafeSelector).Distinct().Take(256).ToList();
        }

        foreach (var host in savedState.ForcedDarkHosts)
        {
            if (!string.IsNullOrWhiteSpace(host))
                ForcedDarkHosts.Add(host);
        }

        bool continueSession = !string.Equals(
            settings.StartupBehavior, "NewTab", StringComparison.OrdinalIgnoreCase);

        foreach (var s in savedState.Spaces.OrderBy(x => x.SortOrder))
        {
            var space = new BrowserSpace(s.Id, s.Name, s.Icon, s.IsIsolated, s.SortOrder, s.UpdatedAt);

            foreach (var t in s.PinnedTabs.OrderBy(x => x.SortOrder))
            {
                space.PinnedTabs.Add(CreateLazyRestoredTab(t, space.Id, true, settings));
            }

            if (continueSession)
            {
                foreach (var t in s.Tabs.OrderBy(x => x.SortOrder))
                {
                    space.Tabs.Add(CreateLazyRestoredTab(t, space.Id, false, settings));
                }

                if (!string.IsNullOrEmpty(s.LastActiveTabId))
                {
                    space.LastActiveTab = space.PinnedTabs.FirstOrDefault(x => x.Id == s.LastActiveTabId)
                                          ?? space.Tabs.FirstOrDefault(x => x.Id == s.LastActiveTabId);
                }
            }

            Spaces.Add(space);
        }

        return Spaces.FirstOrDefault(s => s.Id == savedState.ActiveSpaceId) ?? Spaces[0];
    }

    internal static BrowserTab CreateLazyRestoredTab(LocalTabState dto, string spaceId, bool isPinned, AppSettings settings)
    {
        bool isNewTab = dto.IsNewTabPage || string.IsNullOrWhiteSpace(dto.Url);
        return new BrowserTab(dto.Id)
        {
            SpaceId = spaceId,
            Title = string.IsNullOrWhiteSpace(dto.Title) ? (isNewTab ? "Nueva pestaña" : dto.Url) : dto.Title,
            Url = isNewTab ? string.Empty : dto.Url,
            IsPinned = isPinned,
            IsNewTabPage = isNewTab,
            SortOrder = dto.SortOrder,
            UpdatedAt = dto.UpdatedAt > 0 ? dto.UpdatedAt : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            UseFavicon = string.Equals(settings.TabIconMode, "Favicons", StringComparison.OrdinalIgnoreCase),
            WebView = null,
            IsSuspended = !isNewTab
        };
    }

    internal LocalAppState Capture(string? activeSpaceId, bool adBlockEnabled, bool maximized, AppSettings settings)
    {
        ReindexSpaceSortOrders();

        var state = new LocalAppState
        {
            ActiveSpaceId = activeSpaceId,
            AdBlockEnabled = adBlockEnabled,
            IsWindowMaximized = maximized,
            DeletedSpaces = DeletedSpaces.ToList(),
            DeletedTabs = DeletedTabs.ToList(),
            HiddenSelectorsByHost = HiddenSelectorsByHost.ToDictionary(
                kv => kv.Key,
                kv => kv.Value.ToList(),
                StringComparer.OrdinalIgnoreCase),
            ForcedDarkHosts = ForcedDarkHosts.ToList(),
            Settings = settings.Snapshot()
        };

        foreach (var space in Spaces)
        {
            ReindexSortOrders(space);
            var spaceDto = new LocalSpaceState
            {
                Id = space.Id,
                Name = space.Name,
                Icon = space.Icon,
                IsIsolated = space.IsIsolated,
                SortOrder = space.SortOrder,
                UpdatedAt = space.UpdatedAt,
                LastActiveTabId = space.LastActiveTab?.Id
            };

            spaceDto.PinnedTabs = space.PinnedTabs.Select(t => Snapshot(t, space.Id, true)).ToList();
            spaceDto.Tabs = space.Tabs.Select(t => Snapshot(t, space.Id, false)).ToList();
            state.Spaces.Add(spaceDto);
        }
        return state;
    }

    private static LocalTabState Snapshot(BrowserTab tab, string spaceId, bool pinned) => new()
    {
        Id = tab.Id,
        SpaceId = spaceId,
        Title = tab.Title,
        Url = tab.Url,
        IsPinned = pinned,
        IsNewTabPage = tab.IsNewTabPage,
        SortOrder = tab.SortOrder,
        UpdatedAt = tab.UpdatedAt
    };
}
