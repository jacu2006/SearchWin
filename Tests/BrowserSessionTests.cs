using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin.Tests;

public class BrowserSessionTests
{
    private readonly BrowserSession _session = new();
    private readonly BrowserSpace _space = new("work", "Trabajo", "T", true, updatedAt: 1);
    private readonly BrowserTab _tab = new("a")
    {
        SpaceId = "work", Url = "https://example.org/", IsNewTabPage = false, UpdatedAt = 5
    };

    public BrowserSessionTests()
    {
        _session.Spaces.Add(_space);
        _space.Tabs.Add(_tab);
        _space.LastActiveTab = _tab;
    }

    [Fact]
    public void NewSessionSeparatesSharedAndIsolatedProfiles()
    {
        var session = new BrowserSession();
        var initial = session.CreateDefaultSpaces();
        Assert.False(initial.IsIsolated);
        Assert.True(session.Spaces.Single(s => s.Id == "trabajo").IsIsolated);
        var tab = BrowserSession.AddTab(initial, new AppSettings { TabIconMode = "Letters" });
        Assert.Same(tab, Assert.Single(initial.Tabs));
        Assert.True(tab.IsNewTabPage);
        Assert.False(tab.UseFavicon);
        Assert.Null(tab.WebView);
    }

    [Fact]
    public void RestoreMigratesHostRulesAndPreservesLatestDeletion()
    {
        var state = _session.Capture("work", true, false, new AppSettings());
        state.HiddenSelectorsByHost["example.org"] = ["#banner", "*", "#banner"];
        state.DeletedTabs.Add(new DeletedEntityRecord { Id = "old", DeletedAt = 1 });
        state.DeletedTabs.Add(new DeletedEntityRecord { Id = "old", DeletedAt = 2 });
        var restored = new BrowserSession();
        restored.Restore(state, state.Settings);
        Assert.Equal("#banner", Assert.Single(restored.HiddenSelectorsByHost["https://example.org"]));
        Assert.Equal(2, Assert.Single(restored.DeletedTabs).DeletedAt);
    }

    [Fact]
    public void MoveAndPinMaintainOrderAndPreventDuplicates()
    {
        var other = new BrowserTab("b");
        _space.Tabs.Add(other);
        Assert.True(BrowserSession.MoveTab(_space, _tab, false, 99));
        Assert.Equal(1, _tab.SortOrder);
        Assert.True(BrowserSession.MoveTab(_space, _tab, true, -1));
        Assert.False(BrowserSession.MoveTab(_space, _tab, true, 0));
        Assert.Same(_tab, Assert.Single(_space.PinnedTabs));
        Assert.Same(other, Assert.Single(_space.Tabs));
        Assert.True(_tab.IsPinned);
        Assert.Equal(0, _tab.SortOrder);
    }

    [Theory]
    [InlineData("ContinueSession", 1)]
    [InlineData("NewTab", 0)]
    public void RestoreKeepsPinsAndRespectsStartupBehavior(string startup, int regularCount)
    {
        _space.PinnedTabs.Add(new BrowserTab("pin") { IsNewTabPage = false, Url = _tab.Url });
        var settings = new AppSettings { StartupBehavior = startup };
        var snapshot = _session.Capture(_space.Id, true, false, settings);
        _tab.Url = "https://changed.invalid/";
        settings.StartupBehavior = "other";
        var restored = new BrowserSession().Restore(snapshot, snapshot.Settings);
        Assert.Equal(startup, snapshot.Settings.StartupBehavior);
        Assert.Equal("https://example.org/", snapshot.Spaces[0].Tabs[0].Url);
        Assert.Equal(regularCount, restored.Tabs.Count);
        Assert.Equal(regularCount == 1 ? "a" : null, restored.LastActiveTab?.Id);
        var pin = Assert.Single(restored.PinnedTabs);
        Assert.True(pin.IsPinned && pin.IsSuspended);
        Assert.Null(pin.WebView);
    }

    [Fact]
    public void HistoryIsBoundedButSyncedDeletionsSurviveEviction()
    {
        _session.KnownSyncTabs.Add(_tab.Id);
        _session.RecordClose(_tab);
        for (int i = 0; i < 50; i++)
            _session.RecordClose(new BrowserTab { IsNewTabPage = false, Url = $"https://example.org/{i}" });
        Assert.Equal("a", Assert.Single(_session.DeletedTabs).Id);
        for (int i = 49; i >= 0; i--)
            Assert.Equal($"https://example.org/{i}", _session.PopClosedTab()?.Url);
        Assert.Null(_session.PopClosedTab());
    }

    [Fact]
    public void MergeInvalidatesOldProfileAndDoesNotRevivePendingClose()
    {
        _session.DeletedTabs.Add(new DeletedEntityRecord { Id = "closed" });
        var released = new List<BrowserTab>();
        var invalidated = new List<BrowserSpace>();
        var merger = new SessionMerger(_session, released.Add, invalidated.Add);
        merger.Apply(new SyncResult
        {
            Success = true,
            RemoteSpaces = { new LocalSpaceState { Id = "work", IsIsolated = false, UpdatedAt = 2 } },
            RemotePinnedTabs = { new LocalTabState { SpaceId = "work", Id = "closed" } }
        }, new AppSettings());
        Assert.False(_space.IsIsolated);
        Assert.Same(_space, Assert.Single(invalidated));
        Assert.Same(_tab, Assert.Single(released));
        Assert.Empty(_space.PinnedTabs);
    }

    [Fact]
    public void IncrementalMergeKeepsUnchangedDeviceTabsAndRemovesDeletedOnes()
    {
        _session.RemoteDeviceTabs.Add(new RemoteDeviceTab { Id = "keep", SpaceId = "work", UpdatedAt = 1 });
        _session.RemoteDeviceTabs.Add(new RemoteDeviceTab { Id = "old", SpaceId = "work" });
        var merger = new SessionMerger(_session, _ => { }, _ => { });
        merger.Apply(new SyncResult
        {
            Success = true, IsIncremental = true,
            DeletedTabs = { "old", "a" },
            RemoteDeviceTabs = { new RemoteDeviceTab { Id = "new", SpaceId = "work", UpdatedAt = 2 } }
        }, new AppSettings());
        Assert.Equal(new[] { "new", "keep" }, _session.RemoteDeviceTabs.Select(t => t.Id));
        Assert.Empty(_space.Tabs);
        Assert.Null(_space.LastActiveTab);
    }

    [Fact]
    public void OlderUnpinCannotOverrideNewerPin()
    {
        BrowserSession.MoveTab(_space, _tab, true, 0);
        var merger = new SessionMerger(_session, _ => { }, _ => { });
        var result = new SyncResult { Success = true, UnpinnedTabs = { ["a"] = _tab.UpdatedAt - 1 } };
        merger.Apply(result, new AppSettings());
        Assert.Single(_space.PinnedTabs);
        result.UnpinnedTabs["a"] = _tab.UpdatedAt + 1;
        merger.Apply(result, new AppSettings());
        Assert.Empty(_space.PinnedTabs);
    }
}
