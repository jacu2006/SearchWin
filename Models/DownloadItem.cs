using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SearchWin.Models;

public sealed class DownloadItem : INotifyPropertyChanged
{
    private long _bytesReceived;
    private long _totalBytes;
    private string _statusText = "Descargando...";
    private bool _isInProgress = true;
    private bool _isCompleted;

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;

    public long BytesReceived
    {
        get => _bytesReceived;
        set
        {
            if (_bytesReceived == value) return;
            _bytesReceived = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ProgressPercent));
            OnPropertyChanged(nameof(SizeLabel));
        }
    }

    public long TotalBytes
    {
        get => _totalBytes;
        set
        {
            if (_totalBytes == value) return;
            _totalBytes = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ProgressPercent));
            OnPropertyChanged(nameof(SizeLabel));
        }
    }

    public double ProgressPercent
    {
        get
        {
            if (IsCompleted) return 100.0;
            if (TotalBytes <= 0) return 0.0;
            return Math.Clamp((double)BytesReceived / TotalBytes * 100.0, 0.0, 100.0);
        }
    }

    public string SizeLabel
    {
        get
        {
            if (TotalBytes > 0)
                return $"{FormatBytes(BytesReceived)} / {FormatBytes(TotalBytes)}";
            return BytesReceived > 0 ? FormatBytes(BytesReceived) : StatusText;
        }
    }

    public string StatusText
    {
        get => _statusText;
        set
        {
            if (_statusText == value) return;
            _statusText = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SizeLabel));
        }
    }

    internal string? TabId { get; init; }

    public bool IsInProgress
    {
        get => _isInProgress;
        set
        {
            if (_isInProgress == value) return;
            _isInProgress = value;
            OnPropertyChanged();
        }
    }

    public bool IsCompleted
    {
        get => _isCompleted;
        set
        {
            if (_isCompleted == value) return;
            _isCompleted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ProgressPercent));
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):0.##} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):0.##} GB";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
