using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;

namespace SearchWin.Models;

public class BrowserTab : INotifyPropertyChanged
{
    private string _title = "Nueva pestaña";
    private string _url = string.Empty;
    private bool _isPinned;
    private bool _isSuspended;
    private bool _isActive;
    private bool _isNewTabPage = true;
    private double _readProgress;
    private bool _isReaderMode;
    private bool _isPlayingAudio;
    private bool _isMuted;
    private ImageSource? _faviconSource;
    private bool _useFavicon;
    private string _shortcutIndexBadge = string.Empty;

    public string Id { get; }
    public string SpaceId { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public long UpdatedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public DateTime LastActiveUtc { get; set; } = DateTime.UtcNow;
    public bool IsPausedFromMiniPlayer { get; set; }
    public WebView2? WebView { get; set; }
    internal Task? Initialization { get; set; }
    internal Services.PageActivity? Activity { get; set; }
    internal string? SleepDiagnostic { get; set; }
    internal int? IdleScroll { get; set; }
    internal long IdleRevision { get; set; }
    internal (string Url, int Y)? RestoreScroll { get; set; }
    internal long NavigationVersion { get; set; }

    public BrowserTab(string? id = null)
    {
        Id = string.IsNullOrWhiteSpace(id) ? Guid.NewGuid().ToString("N") : id;
    }

    public void Touch() => UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public bool IsNewTabPage
    {
        get => _isNewTabPage;
        set
        {
            if (_isNewTabPage == value) return;
            _isNewTabPage = value;
            OnPropertyChanged();
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = string.IsNullOrWhiteSpace(value) ? "Nueva pestaña" : value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Letter));
        }
    }

    public string Url
    {
        get => _url;
        set
        {
            if (_url == value) return;
            _url = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Letter));
        }
    }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned == value) return;
            _isPinned = value;
            OnPropertyChanged();
        }
    }

    public bool IsSuspended
    {
        get => _isSuspended;
        set
        {
            if (_isSuspended == value) return;
            _isSuspended = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayOpacity));
            OnPropertyChanged(nameof(StatusBadge));
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowReadProgress));
        }
    }

    public double ReadProgress
    {
        get => _readProgress;
        set
        {
            double clamped = Math.Clamp(value, 0.0, 1.0);
            if (Math.Abs(_readProgress - clamped) < 0.005) return;
            _readProgress = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowReadProgress));
        }
    }

    public bool ShowReadProgress => IsActive && ReadProgress > 0.02;

    public bool IsReaderMode
    {
        get => _isReaderMode;
        set
        {
            if (_isReaderMode == value) return;
            _isReaderMode = value;
            OnPropertyChanged();
        }
    }

    public bool IsPlayingAudio
    {
        get => _isPlayingAudio;
        set
        {
            if (_isPlayingAudio == value) return;
            _isPlayingAudio = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowAudioButton));
            OnPropertyChanged(nameof(AudioGlyph));
            OnPropertyChanged(nameof(AudioTooltip));
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (_isMuted == value) return;
            _isMuted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowAudioButton));
            OnPropertyChanged(nameof(AudioGlyph));
            OnPropertyChanged(nameof(AudioTooltip));
        }
    }

    public bool ShowAudioButton => IsPlayingAudio || IsMuted;

    public string AudioGlyph => IsMuted ? "\uE74F" : "\uE767";

    public string AudioTooltip => IsMuted ? "Activar sonido" : "Silenciar pestaña";

    public ImageSource? FaviconSource
    {
        get => _faviconSource;
        set
        {
            if (ReferenceEquals(_faviconSource, value)) return;
            _faviconSource = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowFavicon));
            OnPropertyChanged(nameof(ShowLetter));
        }
    }

    public bool UseFavicon
    {
        get => _useFavicon;
        set
        {
            if (_useFavicon == value) return;
            _useFavicon = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowFavicon));
            OnPropertyChanged(nameof(ShowLetter));
        }
    }

    public bool ShowFavicon => UseFavicon && FaviconSource != null;
    public bool ShowLetter => !ShowFavicon;

    public string ShortcutIndexBadge
    {
        get => _shortcutIndexBadge;
        set
        {
            if (_shortcutIndexBadge == value) return;
            _shortcutIndexBadge = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowShortcutBadge));
        }
    }

    public bool ShowShortcutBadge => !string.IsNullOrEmpty(ShortcutIndexBadge);

    // Letra inicial del dominio o título para pestañas fijadas al estilo Search Browser
    public string Letter
    {
        get
        {
            if (Uri.TryCreate(Url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
            {
                string host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                    ? uri.Host[4..]
                    : uri.Host;
                if (host.Length > 0)
                    return char.ToUpperInvariant(host[0]).ToString();
            }

            return Title.Length > 0 ? char.ToUpperInvariant(Title[0]).ToString() : "•";
        }
    }

    // Atenúa visualmente las pestañas hibernadas
    public double DisplayOpacity => IsSuspended ? 0.45 : 1.0;

    // Indicador discreto de hibernación
    public string StatusBadge => IsSuspended ? "zz" : string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
