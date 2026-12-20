using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SearchWin.Models;

public class BrowserSpace : INotifyPropertyChanged
{
    private bool _isActive;

    public string Id { get; }
    public string Name { get; set; }
    public string Icon { get; set; }
    private bool _isIsolated;
    public bool IsIsolated
    {
        get => _isIsolated;
        set
        {
            if (_isIsolated == value) return;
            _isIsolated = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsolationLabel));
        }
    }
    public int SortOrder { get; set; }
    public long UpdatedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public ObservableCollection<BrowserTab> PinnedTabs { get; } = new();
    public ObservableCollection<BrowserTab> Tabs { get; } = new();
    public BrowserTab? LastActiveTab { get; set; }

    public BrowserSpace(string id, string name, string icon, bool isIsolated, int sortOrder = 0, long? updatedAt = null)
    {
        Id = id;
        Name = name;
        Icon = icon;
        IsIsolated = isIsolated;
        SortOrder = sortOrder;
        UpdatedAt = updatedAt ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    public void Touch() => UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            OnPropertyChanged();
        }
    }

    public string IsolationLabel => IsIsolated ? "Sesión aislada" : "Sesión compartida";

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
