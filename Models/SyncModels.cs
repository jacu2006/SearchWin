namespace SearchWin.Models;

public sealed class LocalAppState
{
    public string? ActiveSpaceId { get; set; }
    public bool AdBlockEnabled { get; set; } = true;
    public bool IsWindowMaximized { get; set; }
    public List<LocalSpaceState> Spaces { get; set; } = new();
    public List<DeletedEntityRecord> DeletedSpaces { get; set; } = new();
    public List<DeletedEntityRecord> DeletedTabs { get; set; } = new();
    public Dictionary<string, List<string>> HiddenSelectorsByHost { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ForcedDarkHosts { get; set; } = new();
    public AppSettings Settings { get; set; } = new();
}

public sealed class AppSettings
{
    public AppSettings Snapshot() => (AppSettings)MemberwiseClone();

    public string WebViewStyle { get; set; } = "RoundedCard"; // "RoundedCard" | "EdgeToEdge"
    public bool EdgeToEdgeWhenMaximized { get; set; } = false;
    public string SidebarPosition { get; set; } = "Left";     // "Left" | "Right"
    public string TabIconMode { get; set; } = "Favicons";     // "Letters" | "Favicons"
    public string TabDensity { get; set; } = "Spacious";      // "Compact" | "Spacious"
    public string SearchEngine { get; set; } = "DuckDuckGo";  // "DuckDuckGo" | "Google" | "Brave" | "Startpage"
    public string StartupBehavior { get; set; } = "ContinueSession"; // "NewTab" | "ContinueSession"
    public bool OpenLinksInBackground { get; set; }
    public string PerformanceProfile { get; set; } = "Equilibrado";
    public PerformancePreset? Eco { get; set; }
    public PerformancePreset? Balanced { get; set; }
    public PerformancePreset? Performance { get; set; }

    internal string ProfileName => PerformanceProfile is "Eco" or "Rendimiento" ? PerformanceProfile : "Equilibrado";

    internal PerformancePreset Preset
    {
        get
        {
            var preset = ProfileName switch { "Eco" => Eco, "Rendimiento" => Performance, _ => Balanced };
            return preset is { Valid: true } ? preset : PerformancePreset.Default(ProfileName);
        }
        set
        {
            if (!value.Valid) throw new ArgumentOutOfRangeException(nameof(value));
            switch (ProfileName)
            {
                case "Eco": Eco = value; break;
                case "Rendimiento": Performance = value; break;
                default: Balanced = value; break;
            }
        }
    }

    public bool DisableAnimations { get; set; }
}

public sealed class LocalSpaceState
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Icon { get; set; } = "G";
    public bool IsIsolated { get; set; }
    public int SortOrder { get; set; }
    public long UpdatedAt { get; set; }
    public string? LastActiveTabId { get; set; }
    public List<LocalTabState> PinnedTabs { get; set; } = new();
    public List<LocalTabState> Tabs { get; set; } = new();
}

public sealed class LocalTabState
{
    public string Id { get; set; } = string.Empty;
    public string SpaceId { get; set; } = string.Empty;
    public string Title { get; set; } = "Nueva pestaña";
    public string Url { get; set; } = string.Empty;
    public bool IsPinned { get; set; }
    public bool IsNewTabPage { get; set; }
    public int SortOrder { get; set; }
    public long UpdatedAt { get; set; }
}

public sealed class DeletedEntityRecord
{
    public string Id { get; set; } = string.Empty;
    public long DeletedAt { get; set; }
}

public sealed class SyncConfig
{
    public bool Enabled { get; set; }
    public string DatabaseUrl { get; set; } = string.Empty;
    public string EncryptedAuthToken { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = Environment.MachineName;
    public long LastSyncUtc { get; set; }
}

public sealed class RemoteDeviceTab
{
    public string Id { get; set; } = string.Empty;
    public string SpaceId { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public long UpdatedAt { get; set; }

    public string DomainLabel
    {
        get
        {
            if (Uri.TryCreate(Url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
                return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
            return Url;
        }
    }
}

public sealed class SyncResult
{
    public bool Success { get; set; }
    public bool IsIncremental { get; set; }
    public bool HasDeleteConflicts { get; private set; }
    public string Message { get; set; } = string.Empty;
    public long SyncedAtMs { get; set; }
    public HashSet<string> DeletedSpaces { get; } = new();
    public HashSet<string> DeletedTabs { get; } = new();
    public Dictionary<string, long> UnpinnedTabs { get; } = new();
    public List<LocalSpaceState> RemoteSpaces { get; set; } = new();
    public List<LocalTabState> RemotePinnedTabs { get; set; } = new();
    public List<RemoteDeviceTab> RemoteDeviceTabs { get; set; } = new();

    public void AcknowledgeDeletes(LocalAppState sent, List<DeletedEntityRecord> spaces, List<DeletedEntityRecord> tabs)
    {
        if (!Success) return;
        var sentSpaces = sent.DeletedSpaces.ToHashSet();
        var sentTabs = sent.DeletedTabs.ToHashSet();
        var activeSpaces = RemoteSpaces.Select(s => s.Id).ToHashSet();
        var activeTabs = RemotePinnedTabs.Select(t => t.Id).Concat(UnpinnedTabs.Keys).ToHashSet();
        // Un UPDATE sin filas afectadas puede indicar una versión remota más reciente.
        HasDeleteConflicts = sentSpaces.Any(d => activeSpaces.Contains(d.Id)) ||
            sentTabs.Any(d => activeTabs.Contains(d.Id));
        spaces.RemoveAll(d => sentSpaces.Contains(d) && !activeSpaces.Contains(d.Id));
        tabs.RemoveAll(d => sentTabs.Contains(d) && !activeTabs.Contains(d.Id));
    }
}
