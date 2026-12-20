using SearchWin.Models;

namespace SearchWin.Services;

internal sealed class SessionMerger(BrowserSession session, Action<BrowserTab> releaseView, Action<BrowserSpace> invalidateProfile)
{
    internal void Apply(SyncResult result, AppSettings settings)
    {
        var pendingTabs = session.DeletedTabs.Select(d => d.Id).ToHashSet();
        var pendingSpaces = session.DeletedSpaces.Select(d => d.Id).ToHashSet();
        RemoveDeleted(result);
        MergeSpaces(result, pendingSpaces);
        MergePins(result, pendingTabs, settings);
        MergeDeviceTabs(result, pendingTabs);
    }

    private void RemoveDeleted(SyncResult result)
    {
        foreach (var space in session.Spaces.ToList())
        {
            bool removedSpace = result.DeletedSpaces.Contains(space.Id);
            foreach (var tab in space.PinnedTabs.Concat(space.Tabs).ToList())
            {
                bool unpinned = tab.IsPinned && result.UnpinnedTabs.TryGetValue(tab.Id, out long version)
                    && version >= tab.UpdatedAt;
                if (!removedSpace && !result.DeletedTabs.Contains(tab.Id) && !unpinned) continue;
                session.KnownSyncTabs.Remove(tab.Id);
                releaseView(tab);
                space.PinnedTabs.Remove(tab);
                space.Tabs.Remove(tab);
                if (tab == space.LastActiveTab) space.LastActiveTab = null;
            }
            if (removedSpace)
            {
                invalidateProfile(space);
                session.Spaces.Remove(space);
            }
        }
    }

    private void MergeSpaces(SyncResult result, HashSet<string> pendingSpaces)
    {
        foreach (var remoteSpace in result.RemoteSpaces.OrderBy(s => s.SortOrder))
        {
            if (pendingSpaces.Contains(remoteSpace.Id) || !LocalStateService.IsSafeSpaceId(remoteSpace.Id)) continue;
            var existing = session.Spaces.FirstOrDefault(s => s.Id == remoteSpace.Id);
            if (existing == null)
            {
                session.Spaces.Add(new BrowserSpace(
                    remoteSpace.Id,
                    remoteSpace.Name,
                    string.IsNullOrWhiteSpace(remoteSpace.Icon) ? "S" : remoteSpace.Icon,
                    remoteSpace.IsIsolated,
                    remoteSpace.SortOrder,
                    remoteSpace.UpdatedAt));
            }
            else if (remoteSpace.UpdatedAt > existing.UpdatedAt)
            {
                existing.Name = remoteSpace.Name;
                existing.Icon = remoteSpace.Icon;
                if (existing.IsIsolated != remoteSpace.IsIsolated)
                {
                    invalidateProfile(existing);
                    foreach (var tab in existing.PinnedTabs.Concat(existing.Tabs))
                        releaseView(tab);
                    existing.IsIsolated = remoteSpace.IsIsolated;
                }
                existing.SortOrder = remoteSpace.SortOrder;
                existing.UpdatedAt = remoteSpace.UpdatedAt;
            }
        }
    }

    private void MergePins(SyncResult result, HashSet<string> pendingTabs, AppSettings settings)
    {
        foreach (var remotePin in result.RemotePinnedTabs.OrderBy(t => t.SortOrder))
        {
            if (pendingTabs.Contains(remotePin.Id)) continue;
            var ownerSpace = session.Spaces.FirstOrDefault(s => s.Id == remotePin.SpaceId);
            if (ownerSpace == null) continue;

            session.KnownSyncTabs.Add(remotePin.Id);
            var existing = ownerSpace.PinnedTabs.FirstOrDefault(t => t.Id == remotePin.Id);
            if (existing == null)
            {
                var regular = ownerSpace.Tabs.FirstOrDefault(t => t.Id == remotePin.Id);
                if (regular == null)
                {
                    ownerSpace.PinnedTabs.Add(BrowserSession.CreateLazyRestoredTab(remotePin, ownerSpace.Id, true, settings));
                    continue;
                }
                if (regular.UpdatedAt >= remotePin.UpdatedAt) continue;
                ownerSpace.Tabs.Remove(regular);
                regular.IsPinned = true;
                ownerSpace.PinnedTabs.Add(regular);
                existing = regular;
            }
            if (remotePin.UpdatedAt > existing.UpdatedAt)
            {
                if (existing.Url != remotePin.Url) releaseView(existing);
                existing.Title = remotePin.Title;
                existing.Url = remotePin.Url;
                existing.SortOrder = remotePin.SortOrder;
                existing.UpdatedAt = remotePin.UpdatedAt;
            }
        }
    }

    private void MergeDeviceTabs(SyncResult result, HashSet<string> pendingTabs)
    {
        // Conservar las pestañas de otros dispositivos que no cambiaron.
        if (!result.IsIncremental) session.RemoteDeviceTabs.Clear();
        var changed = result.RemotePinnedTabs.Select(t => t.Id).ToHashSet();
        changed.UnionWith(result.UnpinnedTabs.Keys);
        changed.UnionWith(result.DeletedTabs);
        changed.UnionWith(pendingTabs);
        var spaceIds = session.Spaces.Select(s => s.Id).ToHashSet();
        for (int i = session.RemoteDeviceTabs.Count - 1; i >= 0; i--)
        {
            var remote = session.RemoteDeviceTabs[i];
            if (changed.Contains(remote.Id) || !spaceIds.Contains(remote.SpaceId))
                session.RemoteDeviceTabs.RemoveAt(i);
        }
        int index = 0;
        foreach (var rt in result.RemoteDeviceTabs.OrderByDescending(t => t.UpdatedAt))
        {
            if (pendingTabs.Contains(rt.Id) || !spaceIds.Contains(rt.SpaceId)) continue;
            while (index < session.RemoteDeviceTabs.Count && session.RemoteDeviceTabs[index].UpdatedAt >= rt.UpdatedAt)
                index++;
            session.RemoteDeviceTabs.Insert(index++, rt);
        }
    }
}
