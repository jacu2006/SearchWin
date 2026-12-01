using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using SearchWin.Helpers;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin;

public partial class MainWindow : Window
{
    private const double CardCornerRadius = 11.0;
    private const double SidebarExpandedWidth = 250.0;
    private const double AiPanelExpandedWidth = 380.0;
    private static readonly TimeSpan AutoSleepThreshold = TimeSpan.FromMinutes(5);
    private static readonly Duration SidebarAnimationDuration = new(TimeSpan.FromMilliseconds(220));
    private static readonly Duration SplitAnimationDuration = new(TimeSpan.FromMilliseconds(220));

    private sealed record ClosedTabEntry(string SpaceId, string Url, bool IsPinned);

    private const string DocumentHookScript = """
        (() => {
            if (window.__searchWinHooked) return;
            window.__searchWinHooked = true;

            let scrollRaf = 0;
            const reportScroll = () => {
                scrollRaf = 0;
                const doc = document.documentElement;
                const body = document.body;
                const scrollTop = window.scrollY || doc.scrollTop || (body ? body.scrollTop : 0);
                const scrollHeight = Math.max(doc.scrollHeight, body ? body.scrollHeight : 0);
                const maxScroll = scrollHeight - window.innerHeight;
                const value = maxScroll > 40 ? Math.min(1, Math.max(0, scrollTop / maxScroll)) : 0;
                try {
                    window.chrome.webview.postMessage(JSON.stringify({ type: 'scrollProgress', value }));
                } catch {}
            };

            window.addEventListener('scroll', () => {
                if (!scrollRaf) scrollRaf = requestAnimationFrame(reportScroll);
            }, { passive: true });

            document.addEventListener('click', (e) => {
                if (!e.shiftKey) return;
                const link = e.target && e.target.closest ? e.target.closest('a[href]') : null;
                if (!link || !link.href) return;
                if (!/^https?:/i.test(link.href)) return;
                e.preventDefault();
                e.stopPropagation();
                try {
                    window.chrome.webview.postMessage(JSON.stringify({ type: 'glance', url: link.href }));
                } catch {}
            }, true);
        })();
        """;

    private const string ReaderModeScript = """
        (() => {
            if (document.getElementById('__searchwin-reader-root')) return;

            const pickBestContainer = () => {
                const direct = document.querySelector('article, main, [role="main"]');
                if (direct && direct.innerText.trim().length > 250) return direct;

                let best = document.body;
                let bestScore = 0;
                const candidates = document.querySelectorAll('article, main, section, div');
                for (const el of candidates) {
                    const paragraphs = el.querySelectorAll('p');
                    if (paragraphs.length < 2) continue;
                    let textLen = 0;
                    for (const p of paragraphs) textLen += p.innerText.trim().length;
                    if (textLen > bestScore) {
                        bestScore = textLen;
                        best = el;
                    }
                }
                return best || document.body;
            };

            const source = pickBestContainer();
            const title = (document.querySelector('h1')?.innerText || document.title || '').trim();
            const clone = source.cloneNode(true);

            for (const bad of clone.querySelectorAll('script, style, noscript, iframe, nav, aside, footer, form, button, svg')) {
                bad.remove();
            }

            const allowedTags = new Set(['H1', 'H2', 'H3', 'H4', 'P', 'UL', 'OL', 'LI', 'BLOCKQUOTE', 'PRE', 'CODE', 'IMG', 'FIGURE', 'FIGCAPTION']);
            const blocks = [];
            for (const el of clone.querySelectorAll('h1, h2, h3, h4, p, ul, ol, blockquote, pre, figure, img')) {
                if (el.closest('ul, ol, blockquote, pre, figure') && el.tagName !== 'FIGURE') continue;
                if (!allowedTags.has(el.tagName)) continue;
                if (el.tagName === 'IMG') {
                    const w = Number(el.getAttribute('width') || 0);
                    const h = Number(el.getAttribute('height') || 0);
                    if ((w > 0 && w < 80) || (h > 0 && h < 80)) continue;
                } else if (el.innerText.trim().length === 0) {
                    continue;
                }
                blocks.push(el.outerHTML);
            }

            const bodyHtml = blocks.length > 0 ? blocks.join('') : `<p>${source.innerText.replace(/</g, '&lt;')}</p>`;

            document.documentElement.innerHTML = `
                <head>
                    <meta charset="utf-8">
                    <title>${title.replace(/</g, '&lt;')}</title>
                    <style>
                        :root { color-scheme: dark; }
                        @keyframes swReaderFadeIn {
                            from { opacity: 0; transform: translateY(14px); }
                            to { opacity: 1; transform: translateY(0); }
                        }
                        body {
                            margin: 0;
                            padding: 48px 24px 80px;
                            background: #18181B;
                            color: #E4E4E7;
                            font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
                            font-size: 18px;
                            line-height: 1.75;
                            transition: opacity 160ms ease-out;
                        }
                        #__searchwin-reader-root {
                            max-width: 680px;
                            margin: 0 auto;
                            opacity: 0;
                            animation: swReaderFadeIn 320ms cubic-bezier(0.22, 1, 0.36, 1) forwards;
                        }
                        h1 { font-size: 30px; line-height: 1.25; margin: 0 0 28px; color: #FAFAFA; }
                        h2, h3, h4 { color: #FAFAFA; margin: 28px 0 12px; line-height: 1.35; }
                        p { margin: 0 0 18px; }
                        a { color: #93C5FD; }
                        blockquote {
                            margin: 20px 0;
                            padding: 4px 16px;
                            border-left: 3px solid #3F3F46;
                            color: #A1A1AA;
                        }
                        pre, code {
                            background: #27272A;
                            border-radius: 6px;
                            font-family: Consolas, monospace;
                            font-size: 14px;
                        }
                        pre { padding: 14px; overflow-x: auto; }
                        code { padding: 2px 5px; }
                        img { max-width: 100%; height: auto; border-radius: 8px; margin: 16px 0; }
                    </style>
                </head>
                <body>
                    <article id="__searchwin-reader-root">
                        ${title ? `<h1>${title.replace(/</g, '&lt;')}</h1>` : ''}
                        ${bodyHtml}
                    </article>
                </body>`;
        })();
        """;

    private const string HideAnythingPickerScript = """
        (() => {
            if (window.__swHidePickerActive) {
                if (typeof window.__swCancelHidePicker === 'function') window.__swCancelHidePicker();
                return;
            }
            window.__swHidePickerActive = true;
            let hovered = null;
            let prevOutline = '';
            let prevBg = '';
            let prevCursor = document.documentElement.style.cursor;
            document.documentElement.style.cursor = 'crosshair';

            const clearHighlight = () => {
                if (hovered) {
                    hovered.style.outline = prevOutline;
                    hovered.style.backgroundColor = prevBg;
                    hovered = null;
                }
            };

            const buildSelector = (el) => {
                if (!el || el.nodeType !== 1) return '';
                if (el.id && /^[A-Za-z_][\w-]*$/.test(el.id)) {
                    const idSel = '#' + CSS.escape(el.id);
                    if (document.querySelectorAll(idSel).length === 1) return idSel;
                }
                const parts = [];
                let cur = el;
                while (cur && cur.nodeType === 1 && cur !== document.body && cur !== document.documentElement) {
                    let part = cur.tagName.toLowerCase();
                    if (cur.id && /^[A-Za-z_][\w-]*$/.test(cur.id)) {
                        parts.unshift('#' + CSS.escape(cur.id));
                        break;
                    }
                    const classes = Array.from(cur.classList || [])
                        .filter(c => c.length > 2 && !/^\d/.test(c) && !c.includes(':'))
                        .slice(0, 2);
                    if (classes.length > 0) {
                        const clsSel = part + '.' + classes.map(c => CSS.escape(c)).join('.');
                        if (document.querySelectorAll(clsSel).length === 1) {
                            parts.unshift(clsSel);
                            break;
                        }
                    }
                    let idx = 1;
                    let sib = cur.previousElementSibling;
                    while (sib) {
                        if (sib.tagName === cur.tagName) idx++;
                        sib = sib.previousElementSibling;
                    }
                    part += `:nth-of-type(${idx})`;
                    parts.unshift(part);
                    cur = cur.parentElement;
                }
                return parts.join(' > ');
            };

            const onMove = (e) => {
                const target = document.elementFromPoint(e.clientX, e.clientY);
                if (!target || target === hovered || target === document.body || target === document.documentElement) return;
                clearHighlight();
                hovered = target;
                prevOutline = target.style.outline;
                prevBg = target.style.backgroundColor;
                target.style.outline = '2px solid #EF4444';
                target.style.backgroundColor = 'rgba(239,68,68,0.12)';
            };

            const cleanup = () => {
                clearHighlight();
                document.documentElement.style.cursor = prevCursor;
                document.removeEventListener('mousemove', onMove, true);
                document.removeEventListener('click', onClick, true);
                document.removeEventListener('keydown', onKeyDown, true);
                window.__swHidePickerActive = false;
                window.__swCancelHidePicker = null;
            };

            const onClick = (e) => {
                e.preventDefault();
                e.stopPropagation();
                const target = hovered || e.target;
                cleanup();
                if (!target || target === document.body || target === document.documentElement) return;
                const selector = buildSelector(target);
                if (!selector) return;
                let style = document.getElementById('sw-hide-anything');
                if (!style) {
                    style = document.createElement('style');
                    style.id = 'sw-hide-anything';
                    (document.head || document.documentElement).appendChild(style);
                }
                style.textContent += `\n${selector} { display: none !important; }`;
                try {
                    window.chrome.webview.postMessage(JSON.stringify({
                        type: 'hideElement',
                        host: location.hostname,
                        selector
                    }));
                } catch {}
            };

            const onKeyDown = (e) => {
                if (e.key === 'Escape') {
                    e.preventDefault();
                    e.stopPropagation();
                    cleanup();
                }
            };

            window.__swCancelHidePicker = cleanup;
            document.addEventListener('mousemove', onMove, true);
            document.addEventListener('click', onClick, true);
            document.addEventListener('keydown', onKeyDown, true);
        })();
        """;

    private const string TogglePipScript = """
        (async () => {
            try {
                if (document.pictureInPictureElement) {
                    await document.exitPictureInPicture();
                    return 'exited';
                }
                const videos = Array.from(document.querySelectorAll('video'))
                    .filter(v => v.readyState > 0 && !v.disablePictureInPicture);
                if (videos.length === 0) return 'none';
                videos.sort((a, b) => {
                    const scoreA = (a.paused ? 0 : 1000000) + (a.clientWidth * a.clientHeight);
                    const scoreB = (b.paused ? 0 : 1000000) + (b.clientWidth * b.clientHeight);
                    return scoreB - scoreA;
                });
                await videos[0].requestPictureInPicture();
                return 'entered';
            } catch {
                return 'error';
            }
        })();
        """;

    private const string ToggleMediaPlayPauseScript = """
        (() => {
            const media = Array.from(document.querySelectorAll('video, audio'));
            let pausedNow = true;
            for (const m of media) {
                if (m.paused) {
                    m.play().catch(() => {});
                    pausedNow = false;
                } else {
                    m.pause();
                }
            }
            return pausedNow ? 'paused' : 'playing';
        })();
        """;

    // Forzar fondo blanco antes de invertir (invert(0.92) convierte #FFFFFF en #141414 y #000000 en #EBEBEB)
    private const string DarkenPageCss =
        "html { background-color: #FFFFFF !important; filter: invert(0.92) hue-rotate(180deg) !important; } " +
        "img, video, picture, canvas, iframe { filter: invert(1) hue-rotate(180deg) !important; }";

    private readonly string _baseProfileDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SearchWin");

    // Cache de entornos WebView2 por clave ("shared" o el ID del Space aislado)
    private readonly Dictionary<string, Task<CoreWebView2Environment>> _environments = new();
    private readonly ObservableCollection<BrowserSpace> _spaces = new();
    private readonly ObservableCollection<RemoteDeviceTab> _remoteDeviceTabs = new();
    private readonly ObservableCollection<DownloadItem> _downloads = new();
    private readonly Stack<ClosedTabEntry> _closedTabsHistory = new();
    private readonly List<DeletedEntityRecord> _deletedSpaces = new();
    private readonly List<DeletedEntityRecord> _deletedTabs = new();
    private static readonly HttpClient FaviconHttpClient = CreateFaviconHttpClient();
    private readonly Dictionary<string, BitmapImage> _verifiedFaviconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BitmapImage> _fallbackFaviconCache = new(StringComparer.OrdinalIgnoreCase);

    private static HttpClient CreateFaviconHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        return client;
    }

    private readonly Dictionary<string, List<string>> _hiddenSelectorsByHost = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _forcedDarkHosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly AdBlockService _adBlockService = new();
    private readonly LocalStateService _localStateService = new();
    private readonly TursoSyncService _tursoSyncService = new();
    private readonly DispatcherTimer _hibernationTimer = new();
    private readonly DispatcherTimer _sidebarHideTimer = new();
    private readonly DispatcherTimer _edgePollTimer = new();
    private readonly DispatcherTimer _saveStateTimer = new();
    private readonly DispatcherTimer _autoSyncTimer = new();
    private readonly DispatcherTimer _ctrlHoldTimer = new();

    private SyncConfig _syncConfig = new();
    private AppSettings _appSettings = new();
    private bool _isRestoringState;
    private bool _isSyncing;
    private bool _showShortcutBadges;
    private bool _wasWindowMaximized;

    private BrowserSpace _activeSpace = null!;
    private BrowserTab? _activeTab;
    private BrowserTab? _splitTab;
    private BrowserTab? _miniPlayerTab;
    private GlanceWindow? _activeGlanceWindow;
    private DownloadsWindow? _downloadsWindow;
    private SettingsWindow? _settingsWindow;
    private Window? _sidebarOverlayWindow;
    private Border? _sidebarOverlayHost;
    private WebView2? _aiWebView;
    private bool _aiPanelVisible;
    private string _currentAiUrl = "https://gemini.google.com";

    private bool IsSidebarOnRight =>
        string.Equals(_appSettings.SidebarPosition, "Right", StringComparison.OrdinalIgnoreCase);

    private bool IsEdgeToEdgeActive =>
        string.Equals(_appSettings.WebViewStyle, "EdgeToEdge", StringComparison.OrdinalIgnoreCase) ||
        (_appSettings.EdgeToEdgeWhenMaximized && WindowState == WindowState.Maximized);

    private bool AnimationsDisabled => _appSettings.DisableAnimations;

    private ColumnDefinition ActiveEdgeTriggerColumn => IsSidebarOnRight ? BodyCol2 : BodyCol1;

    private bool _isSidebarPinnedOpen = true;
    private bool _isSidebarHoverExpanded;
    private int _openContextMenus;

    // Estado para Drag & Drop de pestañas
    private Point _tabDragStartPoint;
    private BrowserTab? _tabDragCandidate;
    private bool _isDraggingTab;

    public MainWindow()
    {
        InitializeComponent();
        SpacesList.ItemsSource = _spaces;
        RemoteTabsList.ItemsSource = _remoteDeviceTabs;
        Loaded += MainWindow_Loaded;

        _sidebarHideTimer.Interval = TimeSpan.FromMilliseconds(180);
        _sidebarHideTimer.Tick += SidebarHideTimer_Tick;

        _edgePollTimer.Interval = TimeSpan.FromMilliseconds(40);
        _edgePollTimer.Tick += EdgePollTimer_Tick;

        _saveStateTimer.Interval = TimeSpan.FromMilliseconds(1000);
        _saveStateTimer.Tick += (_, _) =>
        {
            _saveStateTimer.Stop();
            SaveLocalStateNow();
        };

        _autoSyncTimer.Interval = TimeSpan.FromSeconds(60);
        _autoSyncTimer.Tick += async (_, _) =>
        {
            if (_syncConfig.Enabled && !_isSyncing)
                await RunTursoSyncAsync();
        };

        _ctrlHoldTimer.Interval = TimeSpan.FromMilliseconds(250);
        _ctrlHoldTimer.Tick += (_, _) =>
        {
            _ctrlHoldTimer.Stop();
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
                (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Alt)) == 0)
            {
                ShowNumericShortcutBadges();
            }
        };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Hook para que WindowStyle="None" + WindowChrome respete la barra de tareas al maximizar
        NativeWindowHelper.AttachWorkAreaMaximizeHook(this);

        // Activa Mica en Windows 11; si falla (Windows 10), mantiene fondo oscuro sólido
        if (!NativeWindowHelper.TryEnableWindows11Mica(this))
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#141417"));
        }

        _syncConfig = _localStateService.LoadSyncConfig();
        UpdateSyncStatusBadge();

        // Restaura estado local offline (con carga diferida de WebView2)
        var savedState = _localStateService.LoadAppState();
        BrowserSpace initialSpace;

        if (savedState?.IsWindowMaximized == true)
        {
            _wasWindowMaximized = true;
            WindowState = WindowState.Maximized;
        }

        if (savedState != null && savedState.Spaces.Count > 0)
        {
            _isRestoringState = true;
            try
            {
                _adBlockService.IsEnabled = savedState.AdBlockEnabled;
                UpdateAdBlockButtonVisual();

                _deletedSpaces.AddRange(savedState.DeletedSpaces);
                _deletedTabs.AddRange(savedState.DeletedTabs);

                foreach (var kv in savedState.HiddenSelectorsByHost)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value.Count > 0)
                        _hiddenSelectorsByHost[kv.Key] = kv.Value.Distinct().ToList();
                }

                foreach (var host in savedState.ForcedDarkHosts)
                {
                    if (!string.IsNullOrWhiteSpace(host))
                        _forcedDarkHosts.Add(host);
                }

                _appSettings = savedState.Settings ?? new AppSettings();
                bool continueSession = !string.Equals(
                    _appSettings.StartupBehavior, "NewTab", StringComparison.OrdinalIgnoreCase);

                foreach (var s in savedState.Spaces.OrderBy(x => x.SortOrder))
                {
                    var space = new BrowserSpace(s.Id, s.Name, s.Icon, s.IsIsolated, s.SortOrder, s.UpdatedAt);

                    foreach (var t in s.PinnedTabs.OrderBy(x => x.SortOrder))
                    {
                        space.PinnedTabs.Add(CreateLazyRestoredTab(t, space.Id, isPinned: true));
                    }

                    if (continueSession)
                    {
                        foreach (var t in s.Tabs.OrderBy(x => x.SortOrder))
                        {
                            space.Tabs.Add(CreateLazyRestoredTab(t, space.Id, isPinned: false));
                        }

                        if (!string.IsNullOrEmpty(s.LastActiveTabId))
                        {
                            space.LastActiveTab = space.PinnedTabs.FirstOrDefault(x => x.Id == s.LastActiveTabId)
                                                  ?? space.Tabs.FirstOrDefault(x => x.Id == s.LastActiveTabId);
                        }
                    }

                    _spaces.Add(space);
                }

                initialSpace = _spaces.FirstOrDefault(s => s.Id == savedState.ActiveSpaceId) ?? _spaces[0];
            }
            finally
            {
                _isRestoringState = false;
            }
        }
        else
        {
            var generalSpace = new BrowserSpace("general", "General", "G", isIsolated: false, sortOrder: 0);
            var workSpace = new BrowserSpace("trabajo", "Trabajo", "T", isIsolated: true, sortOrder: 1);

            _spaces.Add(generalSpace);
            _spaces.Add(workSpace);
            initialSpace = generalSpace;
        }

        // Temporizador de hibernación automática cada 30 segundos
        _hibernationTimer.Interval = TimeSpan.FromSeconds(30);
        _hibernationTimer.Tick += HibernationTimer_Tick;
        _hibernationTimer.Start();

        ApplySettings(_appSettings, persist: false);

        // Si el usuario eligió "Abrir la página Nueva pestaña" al iniciar, crea la Nueva Pestaña
        // ANTES de SwitchSpaceAsync para no despertar ningún Pin (todos los Pins quedan hibernados/cerrados).
        if (string.Equals(_appSettings.StartupBehavior, "NewTab", StringComparison.OrdinalIgnoreCase))
        {
            var freshNewTab = new BrowserTab
            {
                SpaceId = initialSpace.Id,
                Url = string.Empty,
                Title = "Nueva pestaña",
                IsPinned = false,
                IsNewTabPage = true,
                UseFavicon = string.Equals(_appSettings.TabIconMode, "Favicons", StringComparison.OrdinalIgnoreCase)
            };
            initialSpace.Tabs.Add(freshNewTab);
            initialSpace.LastActiveTab = freshNewTab;
            ReindexSortOrders(initialSpace);
        }

        await SwitchSpaceAsync(initialSpace);

        _autoSyncTimer.Start();
        if (_syncConfig.Enabled)
        {
            _ = RunTursoSyncAsync();
        }
    }

    private BrowserTab CreateLazyRestoredTab(LocalTabState dto, string spaceId, bool isPinned)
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
            UseFavicon = string.Equals(_appSettings.TabIconMode, "Favicons", StringComparison.OrdinalIgnoreCase),
            WebView = null,
            IsSuspended = !isNewTab
        };
    }

    #region Gestión de Spaces y Entornos Aislados

    private Task<CoreWebView2Environment> GetEnvironmentForSpaceAsync(BrowserSpace space)
    {
        string envKey = space.IsIsolated ? $"space_{space.Id}" : "shared";
        return GetEnvironmentByKeyAsync(envKey, space.IsIsolated ? space.Id : null);
    }

    private Task<CoreWebView2Environment> GetEnvironmentByKeyAsync(string envKey, string? isolatedSpaceId = null)
    {
        if (!_environments.TryGetValue(envKey, out var envTask))
        {
            string folder = isolatedSpaceId != null
                ? Path.Combine(_baseProfileDir, "Spaces", isolatedSpaceId)
                : Path.Combine(_baseProfileDir, "Shared");

            Directory.CreateDirectory(folder);
            envTask = CoreWebView2Environment.CreateAsync(userDataFolder: folder);
            _environments[envKey] = envTask;
        }

        return envTask;
    }

    private async Task SwitchSpaceAsync(BrowserSpace targetSpace)
    {
        if (_activeSpace != null)
            _activeSpace.IsActive = false;

        if (_splitTab != null)
            CloseSplitView(animate: false);

        _activeSpace = targetSpace;
        _activeSpace.IsActive = true;

        SpaceHeaderText.Text = targetSpace.Name;
        SpaceIsolationText.Text = $"· {targetSpace.IsolationLabel}";
        PinnedTabsList.ItemsSource = targetSpace.PinnedTabs;
        TabsList.ItemsSource = targetSpace.Tabs;

        var tabToFocus = targetSpace.LastActiveTab
                         ?? targetSpace.Tabs.FirstOrDefault()
                         ?? targetSpace.PinnedTabs.FirstOrDefault();

        if (tabToFocus == null)
        {
            await CreateAndActivateTabAsync(targetSpace);
        }
        else
        {
            await ActivateTabAsync(tabToFocus);
        }

        ScheduleStateSave();
    }

    #endregion

    #region Gestión de Pestañas, Nueva Pestaña y WebView2

    private string ResolveNavigationUrl(string input)
    {
        string trimmed = input.Trim();
        string resolved;

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            resolved = uri.ToString();
        }
        else if (trimmed.Contains('.') && !trimmed.Contains(' '))
        {
            resolved = $"https://{trimmed}";
        }
        else
        {
            string encoded = Uri.EscapeDataString(trimmed);
            resolved = _appSettings.SearchEngine switch
            {
                "Google" => $"https://www.google.com/search?q={encoded}",
                "Brave" => $"https://search.brave.com/search?q={encoded}",
                "Startpage" => $"https://www.startpage.com/do/search?q={encoded}",
                _ => $"https://duckduckgo.com/?q={encoded}"
            };
        }

        return AdBlockService.StripTrackingParameters(resolved);
    }

    private async Task<BrowserTab> CreateAndActivateTabAsync(
        BrowserSpace space, string? initialUrl = null, bool isPinned = false, bool activate = true)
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
            UseFavicon = string.Equals(_appSettings.TabIconMode, "Favicons", StringComparison.OrdinalIgnoreCase)
        };

        if (isPinned)
            space.PinnedTabs.Add(tab);
        else
            space.Tabs.Add(tab);

        ReindexSortOrders(space);

        if (activate)
            await ActivateTabAsync(tab);

        if (!isNewTab && cleanInitialUrl != null)
        {
            await EnsureWebViewAndNavigateAsync(tab, space, cleanInitialUrl);
        }

        ScheduleStateSave();
        return tab;
    }

    private async Task EnsureWebViewAndNavigateAsync(BrowserTab tab, BrowserSpace space, string targetUrl)
    {
        string cleanUrl = AdBlockService.StripTrackingParameters(targetUrl);

        if (tab.WebView == null)
        {
            var webView = new WebView2
            {
                // Lienzo blanco estándar web (igual que Brave/Chrome) para no romper sitios claros sin background explícito
                DefaultBackgroundColor = System.Drawing.Color.White,
                Visibility = (tab == _activeTab || tab == _splitTab) ? Visibility.Visible : Visibility.Collapsed
            };

            tab.WebView = webView;
            AttachWebViewToHost(tab, webView);

            webView.KeyDown += TabWebView_KeyDown;
            webView.KeyUp += Window_PreviewKeyUp;
            webView.SizeChanged += TabWebView_SizeChanged;

            var env = await GetEnvironmentForSpaceAsync(space);
            await webView.EnsureCoreWebView2Async(env);

            if (webView.CoreWebView2 != null)
            {
                webView.CoreWebView2.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
                webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                webView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
                webView.CoreWebView2.WebResourceRequested += (s, e) => HandleWebResourceRequested(webView, e);
                webView.CoreWebView2.DownloadStarting += (s, e) => HandleDownloadStarting(e);

                webView.CoreWebView2.PermissionRequested += CoreWebView2_PermissionRequested;
                webView.CoreWebView2.NewWindowRequested += async (s, e) =>
                {
                    e.Handled = true;
                    await CreateAndActivateTabAsync(space, e.Uri, activate: !_appSettings.OpenLinksInBackground);
                };

                webView.CoreWebView2.DOMContentLoaded += async (s, e) =>
                {
                    await ApplyPageCustomizationsAsync(tab);
                    if (tab.UseFavicon)
                        await UpdateTabFaviconAsync(tab, preferLiveWebView: true);
                };

                webView.CoreWebView2.NavigationCompleted += async (s, e) =>
                {
                    if (e.IsSuccess && tab.UseFavicon)
                        await UpdateTabFaviconAsync(tab, preferLiveWebView: true);
                };

                webView.CoreWebView2.FaviconChanged += async (s, e) =>
                {
                    if (tab.UseFavicon)
                        await UpdateTabFaviconAsync(tab, preferLiveWebView: true);
                };

                webView.CoreWebView2.SourceChanged += (s, e) =>
                {
                    string previousUrl = tab.Url;
                    string nextUrl = webView.Source?.ToString() ?? tab.Url;
                    tab.Url = nextUrl;
                    tab.ReadProgress = 0;
                    tab.IsReaderMode = false;
                    tab.Touch();

                    string? prevAuthority = TryExtractAuthority(previousUrl);
                    string? nextAuthority = TryExtractAuthority(nextUrl);
                    if (!string.Equals(prevAuthority, nextAuthority, StringComparison.OrdinalIgnoreCase))
                    {
                        tab.FaviconSource = null;
                        if (tab.UseFavicon && !string.IsNullOrWhiteSpace(nextAuthority))
                            _ = UpdateTabFaviconAsync(tab, preferLiveWebView: false);
                    }

                    ScheduleStateSave();
                    if (tab == _activeTab)
                        SyncChromeWithActiveTab();
                    if (tab == _splitTab)
                        SplitTitleText.Text = tab.Title;
                };

                webView.CoreWebView2.DocumentTitleChanged += (s, e) =>
                {
                    tab.Title = webView.CoreWebView2.DocumentTitle;
                    tab.Touch();
                    ScheduleStateSave();
                    if (tab == _activeTab)
                        Title = $"{tab.Title} - SearchWin";
                    if (tab == _splitTab)
                        SplitTitleText.Text = tab.Title;
                    if (tab == _miniPlayerTab)
                        MiniPlayerTitle.Text = tab.Title;
                };

                webView.CoreWebView2.IsDocumentPlayingAudioChanged += (s, e) =>
                {
                    if (webView.CoreWebView2 == null) return;
                    tab.IsPlayingAudio = webView.CoreWebView2.IsDocumentPlayingAudio;
                    tab.IsMuted = webView.CoreWebView2.IsMuted;
                    if (tab.IsPlayingAudio)
                        tab.IsPausedFromMiniPlayer = false;
                    UpdateMiniPlayer();
                };

                webView.CoreWebView2.WebMessageReceived += (s, e) => HandleWebMessage(tab, space, e);
                await webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(DocumentHookScript);
            }
        }

        if (tab.WebView.CoreWebView2 != null)
        {
            tab.Url = cleanUrl;
            tab.ReadProgress = 0;
            tab.IsReaderMode = false;
            tab.WebView.CoreWebView2.Navigate(cleanUrl);
            ApplyRoundedRegion(tab.WebView);
        }
    }

    private void AttachWebViewToHost(BrowserTab tab, WebView2 webView)
    {
        var targetHost = tab == _splitTab ? SplitWebViewHostGrid : WebViewHostGrid;
        if (webView.Parent is Panel currentParent && currentParent != targetHost)
        {
            currentParent.Children.Remove(webView);
        }

        if (!targetHost.Children.Contains(webView))
        {
            targetHost.Children.Add(webView);
        }
    }

    private void TabWebView_KeyDown(object sender, KeyEventArgs e) => HandleShortcut(e);

    private void TabWebView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is WebView2 webView)
            ApplyRoundedRegion(webView);
    }

    private static void CoreWebView2_PermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        if (e.PermissionKind == CoreWebView2PermissionKind.Notifications)
            e.State = CoreWebView2PermissionState.Deny;
    }

    private void HandleWebResourceRequested(WebView2 webView, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (webView.CoreWebView2 == null) return;

        if (Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) && _adBlockService.ShouldBlock(uri))
        {
            e.Response = webView.CoreWebView2.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        }
    }

    private void HandleWebMessage(BrowserTab tab, BrowserSpace space, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            string json = e.TryGetWebMessageAsString();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("type", out var typeProp))
                return;

            string? type = typeProp.GetString();
            if (type == "scrollProgress" && doc.RootElement.TryGetProperty("value", out var valProp))
            {
                tab.ReadProgress = valProp.GetDouble();
            }
            else if (type == "glance" && doc.RootElement.TryGetProperty("url", out var urlProp))
            {
                string? url = urlProp.GetString();
                if (!string.IsNullOrWhiteSpace(url))
                {
                    _ = OpenGlanceAsync(space, url);
                }
            }
            else if (type == "hideElement" &&
                     doc.RootElement.TryGetProperty("host", out var hostProp) &&
                     doc.RootElement.TryGetProperty("selector", out var selProp))
            {
                string? host = hostProp.GetString();
                string? selector = selProp.GetString();
                if (!string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(selector))
                {
                    if (!_hiddenSelectorsByHost.TryGetValue(host, out var list))
                    {
                        list = new List<string>();
                        _hiddenSelectorsByHost[host] = list;
                    }
                    if (!list.Contains(selector))
                    {
                        list.Add(selector);
                        ScheduleStateSave();
                    }
                }
            }
        }
        catch
        {
            // Ignora mensajes malformados de páginas externas
        }
    }

    private async Task OpenGlanceAsync(BrowserSpace space, string url)
    {
        _activeGlanceWindow?.Close();

        var env = await GetEnvironmentForSpaceAsync(space);
        Point topLeft = WebCardBorder.PointToScreen(new Point(0, 0));
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        var boundsInDips = new Rect(
            topLeft.X / scaleX,
            topLeft.Y / scaleY,
            WebCardBorder.ActualWidth,
            WebCardBorder.ActualHeight);

        _activeGlanceWindow = new GlanceWindow(
            this,
            boundsInDips,
            url,
            env,
            _adBlockService,
            targetUrl => _ = CreateAndActivateTabAsync(space, targetUrl));

        _activeGlanceWindow.Closed += (_, _) => _activeGlanceWindow = null;
        _activeGlanceWindow.Show();
    }

    private async Task NavigateActiveTabAsync(string rawInput)
    {
        if (_activeTab == null) return;

        string input = rawInput.Trim();
        if (string.IsNullOrEmpty(input)) return;

        string targetUrl = ResolveNavigationUrl(input);
        var tab = _activeTab;
        var ownerSpace = _spaces.FirstOrDefault(s => s.Id == tab.SpaceId) ?? _activeSpace;

        if (tab.IsNewTabPage)
        {
            tab.IsNewTabPage = false;
            tab.Title = "Cargando...";
            NewTabOverlay.Visibility = Visibility.Collapsed;
        }

        await EnsureWebViewAndNavigateAsync(tab, ownerSpace, targetUrl);

        if (tab == _activeTab && tab.WebView != null)
        {
            tab.WebView.Visibility = Visibility.Visible;
            ApplyRoundedRegion(tab.WebView);
            if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
            {
                HideHoverSidebarOverlay();
                Activate();
            }
            tab.WebView.Focus();
            SyncChromeWithActiveTab();
        }
        else
        {
            CollapseHoverSidebarIfNeeded();
        }
    }

    private async Task ActivateTabAsync(BrowserTab tab)
    {
        if (_splitTab == tab)
        {
            SwapSplitViewPanes();
            return;
        }

        if (_activeTab != null && _activeTab != tab)
        {
            _activeTab.IsActive = false;
            _activeTab.LastActiveUtc = DateTime.UtcNow;
            if (_activeTab.WebView != null && _activeTab != _splitTab)
                _activeTab.WebView.Visibility = Visibility.Collapsed;
        }

        _activeTab = tab;
        _activeTab.IsActive = true;
        _activeTab.LastActiveUtc = DateTime.UtcNow;
        _activeSpace.LastActiveTab = tab;

        if (tab.IsNewTabPage)
        {
            if (tab.WebView != null)
                tab.WebView.Visibility = Visibility.Collapsed;

            NewTabOverlay.Visibility = Visibility.Visible;
            NewTabSearchBox.Text = string.Empty;
            NewTabPlaceholder.Visibility = Visibility.Visible;

            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (_activeTab == tab && tab.IsNewTabPage)
                {
                    NewTabSearchBox.Focus();
                }
            });
        }
        else
        {
            NewTabOverlay.Visibility = Visibility.Collapsed;

            // Carga diferida: si la pestaña se restauró desde state.json sin WebView2, lo crea al hacer clic
            if (tab.WebView == null && !string.IsNullOrWhiteSpace(tab.Url))
            {
                tab.IsSuspended = false;
                var ownerSpace = _spaces.FirstOrDefault(s => s.Id == tab.SpaceId) ?? _activeSpace;
                await EnsureWebViewAndNavigateAsync(tab, ownerSpace, tab.Url);
            }

            if (tab.WebView != null)
            {
                AttachWebViewToHost(tab, tab.WebView);
                tab.WebView.Visibility = Visibility.Visible;

                if (tab.IsSuspended && tab.WebView.CoreWebView2 != null)
                {
                    if (tab.WebView.CoreWebView2.IsSuspended)
                        tab.WebView.CoreWebView2.Resume();

                    tab.IsSuspended = false;
                }

                ApplyRoundedRegion(tab.WebView);
            }
        }

        SyncChromeWithActiveTab();
        UpdateMiniPlayer();
        ScheduleStateSave();
    }

    private void SyncChromeWithActiveTab()
    {
        if (_activeTab == null) return;

        if (!UrlBox.IsKeyboardFocused)
            UrlBox.Text = _activeTab.IsNewTabPage ? string.Empty : _activeTab.Url;

        Title = $"{_activeTab.Title} - SearchWin";
        BtnBack.IsEnabled = !_activeTab.IsNewTabPage && (_activeTab.WebView?.CanGoBack ?? false);
        BtnForward.IsEnabled = !_activeTab.IsNewTabPage && (_activeTab.WebView?.CanGoForward ?? false);
        UpdateReaderModeButtonVisual();
    }

    private void UpdateReaderModeButtonVisual()
    {
        bool canUseReader = _activeTab is { IsNewTabPage: false, WebView.CoreWebView2: not null };
        bool isActive = canUseReader && _activeTab!.IsReaderMode;

        BtnReaderMode.IsEnabled = canUseReader;
        BtnReaderMode.Background = isActive
            ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2D2D38"))
            : Brushes.Transparent;
        BtnReaderMode.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
            isActive ? "#FAFAFA" : "#A1A1AA"));
    }

    private async Task CloseOrSleepTabAsync(BrowserTab tab, bool forceClose = false)
    {
        if (tab.IsPinned && !forceClose)
        {
            await SleepTabAsync(tab);
            return;
        }

        if (_splitTab == tab)
        {
            CloseSplitView(animate: false);
        }

        // Guarda historial para Ctrl+Shift+T y tombstone para sincronización Turso
        if (!tab.IsNewTabPage && !string.IsNullOrWhiteSpace(tab.Url))
        {
            _closedTabsHistory.Push(new ClosedTabEntry(tab.SpaceId, tab.Url, tab.IsPinned));
            _deletedTabs.Add(new DeletedEntityRecord
            {
                Id = tab.Id,
                DeletedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            });
        }

        var ownerSpace = _spaces.FirstOrDefault(s => s.Id == tab.SpaceId) ?? _activeSpace;
        bool wasActive = tab == _activeTab;

        ownerSpace.PinnedTabs.Remove(tab);
        ownerSpace.Tabs.Remove(tab);
        ReindexSortOrders(ownerSpace);
        ScheduleStateSave();

        if (tab.WebView != null)
        {
            tab.WebView.KeyDown -= TabWebView_KeyDown;
            tab.WebView.KeyUp -= Window_PreviewKeyUp;
            tab.WebView.SizeChanged -= TabWebView_SizeChanged;
            if (tab.WebView.Parent is Panel parent)
                parent.Children.Remove(tab.WebView);
            tab.WebView.Dispose();
            tab.WebView = null;
        }

        if (_miniPlayerTab == tab)
            _miniPlayerTab = null;

        UpdateMiniPlayer();

        if (wasActive)
        {
            _activeTab = null;
            var nextTab = ownerSpace.Tabs.LastOrDefault(t => t != _splitTab)
                          ?? ownerSpace.PinnedTabs.LastOrDefault(t => t != _splitTab);
            if (nextTab != null)
                await ActivateTabAsync(nextTab);
            else
                await CreateAndActivateTabAsync(ownerSpace);
        }
    }

    private async Task ReopenLastClosedTabAsync()
    {
        if (_closedTabsHistory.Count == 0) return;

        var entry = _closedTabsHistory.Pop();
        var targetSpace = _spaces.FirstOrDefault(s => s.Id == entry.SpaceId) ?? _activeSpace;

        if (targetSpace != _activeSpace)
            await SwitchSpaceAsync(targetSpace);

        await CreateAndActivateTabAsync(targetSpace, entry.Url, entry.IsPinned);
    }

    private async Task CycleActiveTabAsync(bool reverse)
    {
        var orderedTabs = _activeSpace.PinnedTabs.Concat(_activeSpace.Tabs).ToList();
        if (orderedTabs.Count <= 1) return;

        int currentIndex = _activeTab != null ? orderedTabs.IndexOf(_activeTab) : -1;
        int nextIndex = currentIndex < 0
            ? 0
            : (reverse
                ? (currentIndex - 1 + orderedTabs.Count) % orderedTabs.Count
                : (currentIndex + 1) % orderedTabs.Count);

        await ActivateTabAsync(orderedTabs[nextIndex]);
    }

    #endregion

    #region Drag & Drop de Pestañas (Reordenar y Fijar/Desfijar)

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
        var sourceCollection = tab.IsPinned ? _activeSpace.PinnedTabs : _activeSpace.Tabs;
        var targetCollection = toPinned ? _activeSpace.PinnedTabs : _activeSpace.Tabs;

        int oldIndex = sourceCollection.IndexOf(tab);
        if (oldIndex < 0) return;

        if (sourceCollection == targetCollection)
        {
            int clampedTarget = Math.Clamp(insertIndex, 0, targetCollection.Count - 1);
            if (oldIndex != clampedTarget)
            {
                targetCollection.Move(oldIndex, clampedTarget);
                ReindexSortOrders(_activeSpace);
                tab.Touch();
                ScheduleStateSave();
            }
            return;
        }

        sourceCollection.RemoveAt(oldIndex);
        tab.IsPinned = toPinned;
        int clampedInsert = Math.Clamp(insertIndex, 0, targetCollection.Count);
        targetCollection.Insert(clampedInsert, tab);
        ReindexSortOrders(_activeSpace);
        tab.Touch();
        ScheduleStateSave();
    }

    #endregion

    #region Split View (Vista dividida con animaciones suaves)

    private async void OpenInSplitView(BrowserTab targetTab)
    {
        if (targetTab == _activeTab)
        {
            var other = _activeSpace.Tabs.FirstOrDefault(t => t != targetTab)
                        ?? _activeSpace.PinnedTabs.FirstOrDefault(t => t != targetTab);
            if (other == null) return;
            targetTab = other;
        }

        if (_splitTab != null && _splitTab != targetTab)
        {
            ReturnTabToPrimaryHost(_splitTab);
        }

        _splitTab = targetTab;
        SplitTitleText.Text = targetTab.Title;

        if (targetTab.IsNewTabPage)
        {
            var ownerSpace = _spaces.FirstOrDefault(s => s.Id == targetTab.SpaceId) ?? _activeSpace;
            targetTab.IsNewTabPage = false;
            await EnsureWebViewAndNavigateAsync(targetTab, ownerSpace, "https://duckduckgo.com");
        }
        else if (targetTab.WebView == null && !string.IsNullOrWhiteSpace(targetTab.Url))
        {
            var ownerSpace = _spaces.FirstOrDefault(s => s.Id == targetTab.SpaceId) ?? _activeSpace;
            targetTab.IsSuspended = false;
            await EnsureWebViewAndNavigateAsync(targetTab, ownerSpace, targetTab.Url);
        }

        if (targetTab.WebView != null)
        {
            AttachWebViewToHost(targetTab, targetTab.WebView);
            // Oculta brevemente el HWND durante la animación de apertura para evitar parpadeos Airspace
            targetTab.WebView.Visibility = Visibility.Collapsed;

            if (targetTab.IsSuspended && targetTab.WebView.CoreWebView2 != null)
            {
                if (targetTab.WebView.CoreWebView2.IsSuspended)
                    targetTab.WebView.CoreWebView2.Resume();
                targetTab.IsSuspended = false;
            }
        }

        if (AnimationsDisabled)
        {
            PrimaryPaneColumn.Width = new GridLength(1, GridUnitType.Star);
            SplitSplitterColumn.Width = new GridLength(6);
            SplitPaneColumn.Width = new GridLength(1, GridUnitType.Star);
            SplitCardBorder.BeginAnimation(WidthProperty, null);
            SplitCardBorder.BeginAnimation(OpacityProperty, null);
            SplitCardBorder.Width = double.NaN;
            SplitCardBorder.Opacity = 1;
            SplitCardBorder.Visibility = Visibility.Visible;
            SplitGridSplitter.Visibility = Visibility.Visible;
            if (_splitTab?.WebView != null)
                _splitTab.WebView.Visibility = Visibility.Visible;
            RefreshSplitAndPrimaryRoundedRegions();
            return;
        }

        double targetWidth = Math.Max(260, (WorkspaceGrid.ActualWidth - 6) / 2.0);

        PrimaryPaneColumn.Width = new GridLength(1, GridUnitType.Star);
        SplitSplitterColumn.Width = new GridLength(6);
        SplitPaneColumn.Width = GridLength.Auto;

        SplitCardBorder.BeginAnimation(WidthProperty, null);
        SplitCardBorder.BeginAnimation(OpacityProperty, null);
        SplitCardBorder.Width = 0;
        SplitCardBorder.Opacity = 0;
        SplitCardBorder.Visibility = Visibility.Visible;
        SplitGridSplitter.Visibility = Visibility.Visible;

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var widthAnim = new DoubleAnimation
        {
            From = 0,
            To = targetWidth,
            Duration = SplitAnimationDuration,
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) =>
        {
            SplitCardBorder.BeginAnimation(WidthProperty, null);
            SplitCardBorder.Width = double.NaN;
            SplitPaneColumn.Width = new GridLength(1, GridUnitType.Star);

            if (_splitTab?.WebView != null)
                _splitTab.WebView.Visibility = Visibility.Visible;

            RefreshSplitAndPrimaryRoundedRegions();
        };

        var opacityAnim = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = SplitAnimationDuration,
            EasingFunction = easing
        };

        SplitCardBorder.BeginAnimation(WidthProperty, widthAnim);
        SplitCardBorder.BeginAnimation(OpacityProperty, opacityAnim);
    }

    private void ReturnTabToPrimaryHost(BrowserTab tab)
    {
        if (tab.WebView == null) return;

        SplitWebViewHostGrid.Children.Remove(tab.WebView);
        if (!WebViewHostGrid.Children.Contains(tab.WebView))
            WebViewHostGrid.Children.Add(tab.WebView);

        tab.WebView.Visibility = tab == _activeTab ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CloseSplitView(bool animate = true)
    {
        var tabToReturn = _splitTab;
        _splitTab = null;

        if (!animate || AnimationsDisabled || SplitCardBorder.Visibility != Visibility.Visible)
        {
            if (tabToReturn != null)
                ReturnTabToPrimaryHost(tabToReturn);

            SplitCardBorder.BeginAnimation(WidthProperty, null);
            SplitCardBorder.BeginAnimation(OpacityProperty, null);
            SplitCardBorder.Width = double.NaN;
            SplitCardBorder.Opacity = 1;
            SplitGridSplitter.Visibility = Visibility.Collapsed;
            SplitCardBorder.Visibility = Visibility.Collapsed;
            SplitSplitterColumn.Width = new GridLength(0);
            SplitPaneColumn.Width = new GridLength(0);
            PrimaryPaneColumn.Width = new GridLength(1, GridUnitType.Star);
            RefreshSplitAndPrimaryRoundedRegions();
            return;
        }

        if (tabToReturn?.WebView != null)
            tabToReturn.WebView.Visibility = Visibility.Collapsed;

        double startWidth = SplitCardBorder.ActualWidth > 0 ? SplitCardBorder.ActualWidth : 300;
        SplitPaneColumn.Width = GridLength.Auto;
        SplitCardBorder.Width = startWidth;
        SplitGridSplitter.Visibility = Visibility.Collapsed;
        SplitSplitterColumn.Width = new GridLength(0);

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var widthAnim = new DoubleAnimation
        {
            From = startWidth,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(200)),
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) =>
        {
            if (tabToReturn != null)
                ReturnTabToPrimaryHost(tabToReturn);

            SplitCardBorder.BeginAnimation(WidthProperty, null);
            SplitCardBorder.BeginAnimation(OpacityProperty, null);
            SplitCardBorder.Width = double.NaN;
            SplitCardBorder.Opacity = 1;
            SplitCardBorder.Visibility = Visibility.Collapsed;
            SplitPaneColumn.Width = new GridLength(0);
            PrimaryPaneColumn.Width = new GridLength(1, GridUnitType.Star);
            RefreshSplitAndPrimaryRoundedRegions();
        };

        var opacityAnim = new DoubleAnimation
        {
            From = SplitCardBorder.Opacity,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = easing
        };

        SplitCardBorder.BeginAnimation(WidthProperty, widthAnim);
        SplitCardBorder.BeginAnimation(OpacityProperty, opacityAnim);
    }

    private async void SwapSplitViewPanes()
    {
        if (_splitTab == null || _activeTab == null) return;

        var oldActive = _activeTab;
        var oldSplit = _splitTab;

        oldActive.IsActive = false;
        _splitTab = oldActive;
        _activeTab = oldSplit;
        _activeTab.IsActive = true;
        _activeSpace.LastActiveTab = _activeTab;

        if (oldActive.WebView != null)
        {
            AttachWebViewToHost(oldActive, oldActive.WebView);
            oldActive.WebView.Visibility = Visibility.Visible;
        }

        if (oldSplit.WebView != null)
        {
            AttachWebViewToHost(oldSplit, oldSplit.WebView);
            oldSplit.WebView.Visibility = Visibility.Visible;
        }

        NewTabOverlay.Visibility = _activeTab.IsNewTabPage ? Visibility.Visible : Visibility.Collapsed;
        SplitTitleText.Text = _splitTab.Title;
        SyncChromeWithActiveTab();
        RefreshSplitAndPrimaryRoundedRegions();
        await Task.CompletedTask;
    }

    private void RefreshSplitAndPrimaryRoundedRegions()
    {
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_activeTab is { IsNewTabPage: false, WebView: not null })
                ApplyRoundedRegion(_activeTab.WebView);
            if (_splitTab?.WebView != null)
                ApplyRoundedRegion(_splitTab.WebView);
        });
    }

    private void SplitGridSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        => RefreshSplitAndPrimaryRoundedRegions();

    private void SplitCardBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_splitTab?.WebView != null && _splitTab.WebView.Visibility == Visibility.Visible)
            ApplyRoundedRegion(_splitTab.WebView);
    }

    private void MenuOpenSplitView_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab tab)
            OpenInSplitView(tab);
    }

    private void BtnSwapSplitView_Click(object sender, RoutedEventArgs e) => SwapSplitViewPanes();

    private void BtnCloseSplitView_Click(object sender, RoutedEventArgs e) => CloseSplitView();

    #endregion

    #region Modo Lectura y Panel Lateral de IA

    private async Task ToggleReaderModeAsync()
    {
        if (_activeTab is not { IsNewTabPage: false, WebView.CoreWebView2: not null })
            return;

        if (!_activeTab.IsReaderMode)
        {
            await _activeTab.WebView.CoreWebView2.ExecuteScriptAsync(ReaderModeScript);
            if (AnimationsDisabled)
            {
                await _activeTab.WebView.CoreWebView2.ExecuteScriptAsync(
                    "const r = document.getElementById('__searchwin-reader-root'); if (r) { r.style.animation = 'none'; r.style.opacity = '1'; }");
            }
            _activeTab.IsReaderMode = true;
            UpdateReaderModeButtonVisual();
        }
        else
        {
            if (!AnimationsDisabled)
            {
                await _activeTab.WebView.CoreWebView2.ExecuteScriptAsync("document.body.style.opacity = '0';");
                await Task.Delay(150);
            }
            _activeTab.IsReaderMode = false;
            UpdateReaderModeButtonVisual();
            _activeTab.WebView.Reload();
        }
    }

    private async void BtnReaderMode_Click(object sender, RoutedEventArgs e) => await ToggleReaderModeAsync();

    private async Task ToggleAiPanelAsync()
    {
        _aiPanelVisible = !_aiPanelVisible;
        bool opening = _aiPanelVisible;

        if (opening)
        {
            AiPanelContainer.Visibility = Visibility.Visible;
            AiPanelContainer.IsHitTestVisible = true;
            if (_aiWebView != null)
                _aiWebView.Visibility = Visibility.Collapsed;
        }
        else
        {
            AiPanelContainer.IsHitTestVisible = false;
            // Ocultar el HWND inmediatamente para que nunca quede superpuesto por Airspace
            if (_aiWebView != null)
                _aiWebView.Visibility = Visibility.Collapsed;
        }

        if (AnimationsDisabled)
        {
            AiPanelContainer.BeginAnimation(WidthProperty, null);
            AiPanelContainer.BeginAnimation(OpacityProperty, null);
            AiPanelContainer.Width = opening ? AiPanelExpandedWidth : 0.0;
            AiPanelContainer.Opacity = opening ? 1.0 : 0.0;
            AiPanelContainer.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;

            if (opening && _aiWebView == null)
                await InitializeAiWebViewAsync(_currentAiUrl);

            if (_aiWebView != null)
            {
                _aiWebView.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
                if (opening)
                    ApplyRoundedRegion(_aiWebView);
            }

            RefreshSplitAndPrimaryRoundedRegions();
            return;
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var widthAnim = new DoubleAnimation
        {
            To = opening ? AiPanelExpandedWidth : 0.0,
            Duration = SidebarAnimationDuration,
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) =>
        {
            if (!_aiPanelVisible)
            {
                AiPanelContainer.Visibility = Visibility.Collapsed;
                if (_aiWebView != null)
                    _aiWebView.Visibility = Visibility.Collapsed;
            }
            else if (_aiWebView != null)
            {
                _aiWebView.Visibility = Visibility.Visible;
                ApplyRoundedRegion(_aiWebView);
            }

            RefreshSplitAndPrimaryRoundedRegions();
        };

        var opacityAnim = new DoubleAnimation
        {
            To = opening ? 1.0 : 0.0,
            Duration = SidebarAnimationDuration,
            EasingFunction = easing
        };

        AiPanelContainer.BeginAnimation(WidthProperty, widthAnim);
        AiPanelContainer.BeginAnimation(OpacityProperty, opacityAnim);

        if (opening && _aiWebView == null)
        {
            await InitializeAiWebViewAsync(_currentAiUrl);
        }
    }

    private async Task InitializeAiWebViewAsync(string initialUrl)
    {
        _aiWebView = new WebView2
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 24, 24, 27),
            Visibility = _aiPanelVisible ? Visibility.Visible : Visibility.Collapsed
        };

        _aiWebView.SizeChanged += AiWebView_SizeChanged;
        _aiWebView.KeyDown += TabWebView_KeyDown;
        AiWebViewHostGrid.Children.Add(_aiWebView);

        var sharedEnv = await GetEnvironmentByKeyAsync("shared");
        await _aiWebView.EnsureCoreWebView2Async(sharedEnv);

        if (_aiWebView.CoreWebView2 != null)
        {
            _aiWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _aiWebView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            _aiWebView.CoreWebView2.WebResourceRequested += (s, e) => HandleWebResourceRequested(_aiWebView, e);
            _aiWebView.CoreWebView2.PermissionRequested += CoreWebView2_PermissionRequested;
            _aiWebView.CoreWebView2.Navigate(initialUrl);
        }

        if (_aiPanelVisible)
            ApplyRoundedRegion(_aiWebView);
    }

    private void AiWebView_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_aiWebView != null && _aiPanelVisible)
            ApplyRoundedRegion(_aiWebView);
    }

    private void AiCardBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_aiWebView != null && _aiPanelVisible)
            ApplyRoundedRegion(_aiWebView);
    }

    private async void BtnAiPanelToggle_Click(object sender, RoutedEventArgs e) => await ToggleAiPanelAsync();

    private async void BtnAiProvider_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string url) return;

        _currentAiUrl = url;
        UpdateAiProviderButtonStyles(btn);

        if (_aiWebView == null)
            await InitializeAiWebViewAsync(url);
        else if (_aiWebView.CoreWebView2 != null)
            _aiWebView.CoreWebView2.Navigate(url);
    }

    private void UpdateAiProviderButtonStyles(Button activeButton)
    {
        var activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#27272E"));
        var activeFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FAFAFA"));
        var inactiveFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A1A1AA"));

        foreach (var b in new[] { BtnAiGemini, BtnAiChatGpt, BtnAiClaude })
        {
            if (b == activeButton)
            {
                b.Background = activeBg;
                b.Foreground = activeFg;
            }
            else
            {
                b.Background = Brushes.Transparent;
                b.Foreground = inactiveFg;
            }
        }
    }

    #endregion

    #region AdBlock y Audio Mute

    private void BtnAdBlockToggle_Click(object sender, RoutedEventArgs e)
    {
        _adBlockService.IsEnabled = !_adBlockService.IsEnabled;
        UpdateAdBlockButtonVisual();
        ScheduleStateSave();

        // Recarga automáticamente para aplicar los cambios de bloqueo inmediatamente
        if (_activeTab is { IsNewTabPage: false, WebView: not null })
            _activeTab.WebView.Reload();

        if (_splitTab is { IsNewTabPage: false, WebView: not null })
            _splitTab.WebView.Reload();
    }

    private void UpdateAdBlockButtonVisual()
    {
        BtnAdBlockToggle.Content = _adBlockService.IsEnabled ? "AdBlock: ON" : "AdBlock: OFF";
        BtnAdBlockToggle.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
            _adBlockService.IsEnabled ? "#34D399" : "#71717A"));
    }

    private void BtnToggleAudioMute_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is not BrowserTab tab) return;
        if (tab.WebView?.CoreWebView2 == null) return;

        bool nextMuted = !tab.WebView.CoreWebView2.IsMuted;
        tab.WebView.CoreWebView2.IsMuted = nextMuted;
        tab.IsMuted = nextMuted;
    }

    #endregion

    #region Hibernación de Pestañas (TrySuspendAsync)

    private async void HibernationTimer_Tick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;

        foreach (var space in _spaces)
        {
            var allTabs = space.PinnedTabs.Concat(space.Tabs).ToList();
            foreach (var tab in allTabs)
            {
                if (tab.IsActive || tab == _splitTab || tab.IsSuspended || tab.IsNewTabPage || tab.WebView?.CoreWebView2 == null)
                    continue;

                if (tab.WebView.CoreWebView2.IsDocumentPlayingAudio)
                    continue;

                if (now - tab.LastActiveUtc >= AutoSleepThreshold)
                {
                    await SleepTabAsync(tab);
                }
            }
        }
    }

    private async Task SleepTabAsync(BrowserTab tab)
    {
        if (tab.WebView?.CoreWebView2 == null || tab.IsSuspended)
            return;

        if (tab == _splitTab)
            CloseSplitView(animate: false);

        if (tab == _activeTab)
        {
            var fallback = _activeSpace.Tabs.FirstOrDefault(t => t != tab && t != _splitTab)
                           ?? _activeSpace.PinnedTabs.FirstOrDefault(t => t != tab && t != _splitTab);

            if (fallback != null)
            {
                await ActivateTabAsync(fallback);
            }
            else
            {
                tab.IsActive = false;
                tab.WebView.Visibility = Visibility.Collapsed;
                _activeTab = null;
            }
        }
        else
        {
            tab.WebView.Visibility = Visibility.Collapsed;
        }

        await Task.Delay(150);

        try
        {
            if (tab.WebView?.CoreWebView2 != null && tab.WebView.Visibility != Visibility.Visible)
            {
                bool suspended = await tab.WebView.CoreWebView2.TrySuspendAsync();
                if (suspended)
                    tab.IsSuspended = true;
            }
        }
        catch
        {
            // TrySuspendAsync puede fallar si la página tiene una descarga o bloqueo activo; es seguro ignorarlo
        }
    }

    #endregion

    #region Recorte Redondeado y Barra Lateral Animada con Auto-ocultado

    private void WebCardBorder_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_activeTab is { IsNewTabPage: false, WebView: not null })
            ApplyRoundedRegion(_activeTab.WebView);
    }

    private void ApplyRoundedRegion(WebView2 webView)
    {
        if (webView.Handle == IntPtr.Zero || webView.ActualWidth <= 0 || webView.ActualHeight <= 0)
            return;

        double radius = IsEdgeToEdgeActive ? 0.0 : CardCornerRadius;

        NativeWindowHelper.ApplyRoundedCornersToHwnd(
            webView.Handle,
            this,
            webView.ActualWidth,
            webView.ActualHeight,
            radius);
    }

    private void AnimateSidebar(bool show)
    {
        double targetWidth = show ? SidebarExpandedWidth : 0.0;
        double targetOpacity = show ? 1.0 : 0.0;

        SidebarContainer.IsHitTestVisible = show;
        ActiveEdgeTriggerColumn.Width = (!show && !_isSidebarPinnedOpen) ? new GridLength(8) : new GridLength(0);
        WebCardBorder.Margin = new Thickness(0);

        if (AnimationsDisabled)
        {
            SidebarContainer.BeginAnimation(WidthProperty, null);
            SidebarContainer.BeginAnimation(OpacityProperty, null);
            SidebarContainer.Width = targetWidth;
            SidebarContainer.Opacity = targetOpacity;
            RefreshSplitAndPrimaryRoundedRegions();
            return;
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        var widthAnim = new DoubleAnimation
        {
            To = targetWidth,
            Duration = SidebarAnimationDuration,
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) => RefreshSplitAndPrimaryRoundedRegions();

        var opacityAnim = new DoubleAnimation
        {
            To = targetOpacity,
            Duration = SidebarAnimationDuration,
            EasingFunction = easing
        };

        SidebarContainer.BeginAnimation(WidthProperty, widthAnim);
        SidebarContainer.BeginAnimation(OpacityProperty, opacityAnim);
    }

    private bool IsSearchWinForeground()
        => IsActive ||
           (_sidebarOverlayWindow?.IsActive == true) ||
           (_activeGlanceWindow?.IsActive == true) ||
           (_downloadsWindow?.IsActive == true) ||
           (_settingsWindow?.IsActive == true);

    private void EnsureSidebarParentedTo(Border targetHost)
    {
        if (SidebarPanel.Parent == targetHost)
            return;

        if (SidebarPanel.Parent is Border currentHost)
            currentHost.Child = null;

        targetHost.Child = SidebarPanel;
    }

    private void EnsureSidebarOverlayWindow()
    {
        if (_sidebarOverlayWindow != null)
            return;

        _sidebarOverlayHost = new Border
        {
            Width = SidebarExpandedWidth,
            HorizontalAlignment = IsSidebarOnRight ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Background = Brushes.Transparent,
            BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2E2E34")),
            BorderThickness = IsSidebarOnRight ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0)
        };

        var rootClipGrid = new Grid { ClipToBounds = true };
        rootClipGrid.Children.Add(_sidebarOverlayHost);

        _sidebarOverlayWindow = new Window
        {
            Owner = this,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = false,
            ShowActivated = false,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#141417")),
            Foreground = Foreground,
            Content = rootClipGrid
        };

        _sidebarOverlayWindow.SourceInitialized += (_, _) =>
        {
            if (_sidebarOverlayWindow != null && !NativeWindowHelper.TryEnableWindows11Mica(_sidebarOverlayWindow))
            {
                _sidebarOverlayWindow.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#141417"));
            }
        };

        _sidebarOverlayWindow.PreviewKeyDown += SidebarOverlayWindow_PreviewKeyDown;
        _sidebarOverlayWindow.PreviewKeyUp += Window_PreviewKeyUp;
        _sidebarOverlayWindow.MouseEnter += SidebarContainer_MouseEnter;
        _sidebarOverlayWindow.MouseLeave += SidebarContainer_MouseLeave;
        _sidebarOverlayWindow.Deactivated += (_, _) => ScheduleForegroundCheck();
    }

    private void SidebarOverlayWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ClearShortcutBadges();
            HideHoverSidebarOverlay();
            Activate();
            return;
        }

        Window_PreviewKeyDown(sender, e);
    }

    private (double BodyLeft, double BodyTop, double BodyWidth, double BodyHeight) GetBodyRectInDips()
    {
        Point topLeftPx = BodyGrid.PointToScreen(new Point(0, 0));
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        return (
            topLeftPx.X / scaleX,
            topLeftPx.Y / scaleY,
            BodyGrid.ActualWidth,
            BodyGrid.ActualHeight);
    }

    private void SyncOverlayWindowBounds(bool setFullWidth)
    {
        if (_sidebarOverlayWindow == null) return;

        var (bodyLeft, bodyTop, bodyWidth, bodyHeight) = GetBodyRectInDips();
        double targetWidth = setFullWidth ? SidebarExpandedWidth : _sidebarOverlayWindow.Width;

        if (_sidebarOverlayHost != null)
        {
            _sidebarOverlayHost.HorizontalAlignment = IsSidebarOnRight ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _sidebarOverlayHost.BorderThickness = IsSidebarOnRight ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0);
        }

        _sidebarOverlayWindow.Top = bodyTop;
        _sidebarOverlayWindow.Height = Math.Max(200, bodyHeight - (IsEdgeToEdgeActive ? 0 : 8));
        _sidebarOverlayWindow.Left = IsSidebarOnRight ? (bodyLeft + bodyWidth - targetWidth) : bodyLeft;
        if (setFullWidth)
            _sidebarOverlayWindow.Width = SidebarExpandedWidth;
    }

    private void ShowHoverSidebarOverlay(bool activate = false)
    {
        if (_isSidebarPinnedOpen)
            return;

        _sidebarHideTimer.Stop();
        _isSidebarHoverExpanded = true;

        EnsureSidebarOverlayWindow();
        EnsureSidebarParentedTo(_sidebarOverlayHost!);

        bool wasVisible = _sidebarOverlayWindow!.IsVisible;
        _sidebarOverlayWindow.BeginAnimation(WidthProperty, null);
        _sidebarOverlayWindow.BeginAnimation(LeftProperty, null);

        var (bodyLeft, bodyTop, bodyWidth, bodyHeight) = GetBodyRectInDips();
        double startWidth = wasVisible ? _sidebarOverlayWindow.Width : 24.0;
        double startLeft = IsSidebarOnRight ? (bodyLeft + bodyWidth - startWidth) : bodyLeft;
        double endLeft = IsSidebarOnRight ? (bodyLeft + bodyWidth - SidebarExpandedWidth) : bodyLeft;

        if (_sidebarOverlayHost != null)
        {
            _sidebarOverlayHost.HorizontalAlignment = IsSidebarOnRight ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _sidebarOverlayHost.BorderThickness = IsSidebarOnRight ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0);
        }

        _sidebarOverlayWindow.Top = bodyTop;
        _sidebarOverlayWindow.Height = Math.Max(200, bodyHeight - (IsEdgeToEdgeActive ? 0 : 8));

        if (AnimationsDisabled)
        {
            _sidebarOverlayWindow.ShowActivated = activate;
            _sidebarOverlayWindow.Left = endLeft;
            _sidebarOverlayWindow.Width = SidebarExpandedWidth;
            if (!wasVisible)
                _sidebarOverlayWindow.Show();
            else if (activate)
                _sidebarOverlayWindow.Activate();
            return;
        }

        if (!wasVisible)
        {
            _sidebarOverlayWindow.ShowActivated = activate;
            _sidebarOverlayWindow.Left = startLeft;
            _sidebarOverlayWindow.Width = startWidth;
            _sidebarOverlayWindow.Show();
        }
        else if (activate)
        {
            _sidebarOverlayWindow.Activate();
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(180));
        var widthAnim = new DoubleAnimation
        {
            From = startWidth,
            To = SidebarExpandedWidth,
            Duration = duration,
            EasingFunction = easing
        };

        widthAnim.Completed += (_, _) =>
        {
            if (_isSidebarHoverExpanded && _sidebarOverlayWindow != null)
            {
                _sidebarOverlayWindow.BeginAnimation(WidthProperty, null);
                _sidebarOverlayWindow.BeginAnimation(LeftProperty, null);
                _sidebarOverlayWindow.Width = SidebarExpandedWidth;
                _sidebarOverlayWindow.Left = endLeft;
            }
        };

        _sidebarOverlayWindow.BeginAnimation(WidthProperty, widthAnim);
        if (IsSidebarOnRight)
        {
            var leftAnim = new DoubleAnimation
            {
                From = startLeft,
                To = endLeft,
                Duration = duration,
                EasingFunction = easing
            };
            _sidebarOverlayWindow.BeginAnimation(LeftProperty, leftAnim);
        }
    }

    private void HideHoverSidebarOverlay(bool immediate = false)
    {
        _sidebarHideTimer.Stop();
        _isSidebarHoverExpanded = false;

        if (_sidebarOverlayWindow == null || !_sidebarOverlayWindow.IsVisible)
            return;

        _sidebarOverlayWindow.BeginAnimation(WidthProperty, null);
        _sidebarOverlayWindow.BeginAnimation(LeftProperty, null);

        if (immediate || AnimationsDisabled)
        {
            _sidebarOverlayWindow.Hide();
            return;
        }

        double currentWidth = _sidebarOverlayWindow.ActualWidth > 0
            ? _sidebarOverlayWindow.ActualWidth
            : SidebarExpandedWidth;

        var (bodyLeft, _, bodyWidth, _) = GetBodyRectInDips();
        double endWidth = 16.0;
        double startLeft = _sidebarOverlayWindow.Left;
        double endLeft = IsSidebarOnRight ? (bodyLeft + bodyWidth - endWidth) : bodyLeft;

        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(150));
        var slideOut = new DoubleAnimation
        {
            From = currentWidth,
            To = endWidth,
            Duration = duration,
            EasingFunction = easing
        };

        slideOut.Completed += (_, _) =>
        {
            if (!_isSidebarHoverExpanded && !_isSidebarPinnedOpen && _sidebarOverlayWindow != null)
            {
                _sidebarOverlayWindow.BeginAnimation(WidthProperty, null);
                _sidebarOverlayWindow.BeginAnimation(LeftProperty, null);
                _sidebarOverlayWindow.Hide();
            }
        };

        _sidebarOverlayWindow.BeginAnimation(WidthProperty, slideOut);
        if (IsSidebarOnRight)
        {
            var leftAnim = new DoubleAnimation
            {
                From = startLeft,
                To = endLeft,
                Duration = duration,
                EasingFunction = easing
            };
            _sidebarOverlayWindow.BeginAnimation(LeftProperty, leftAnim);
        }
    }

    private void ScheduleForegroundCheck()
    {
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!IsSearchWinForeground())
                ClearShortcutBadges();

            if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded &&
                !IsSearchWinForeground() &&
                _openContextMenus == 0 && !_isDraggingTab)
            {
                HideHoverSidebarOverlay(immediate: true);
            }
        });
    }

    private void ToggleSidebarPinned()
    {
        _sidebarHideTimer.Stop();
        _isSidebarPinnedOpen = !_isSidebarPinnedOpen;
        _isSidebarHoverExpanded = false;

        if (_isSidebarPinnedOpen)
        {
            _edgePollTimer.Stop();
            HideHoverSidebarOverlay(immediate: true);
            EnsureSidebarParentedTo(SidebarContainer);
            AnimateSidebar(true);
        }
        else
        {
            EnsureSidebarParentedTo(SidebarContainer);
            _edgePollTimer.Start();
            AnimateSidebar(false);
        }
    }

    private void BtnToggleSidebar_Click(object sender, RoutedEventArgs e) => ToggleSidebarPinned();

    private void EdgePollTimer_Tick(object? sender, EventArgs e)
    {
        if (_showShortcutBadges && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
            ClearShortcutBadges();

        if (_isSidebarPinnedOpen || WindowState == WindowState.Minimized)
        {
            _edgePollTimer.Stop();
            return;
        }

        bool appIsForeground = IsSearchWinForeground();
        if (!appIsForeground)
        {
            if (_isSidebarHoverExpanded && _openContextMenus == 0 && !_isDraggingTab)
                HideHoverSidebarOverlay(immediate: true);
            return;
        }

        if (!NativeWindowHelper.TryGetCursorPositionInDips(this, out var pt))
            return;

        bool withinVerticalBounds = pt.Y >= 36 && pt.Y <= ActualHeight;
        bool onTriggerEdge = IsSidebarOnRight
            ? (pt.X >= ActualWidth - 10 && pt.X <= ActualWidth)
            : (pt.X >= 0 && pt.X <= 10);

        if (!_isSidebarHoverExpanded)
        {
            if (IsActive && withinVerticalBounds && onTriggerEdge)
            {
                ShowHoverSidebarOverlay(activate: false);
            }
        }
        else
        {
            if (ShouldKeepHoverSidebarOpen(pt))
            {
                _sidebarHideTimer.Stop();
            }
            else if (!_sidebarHideTimer.IsEnabled)
            {
                _sidebarHideTimer.Start();
            }
        }
    }

    private bool IsCursorInSidebarZone(Point cursorInWindowDips)
    {
        if (cursorInWindowDips.Y < 36 || cursorInWindowDips.Y > ActualHeight)
            return false;

        return IsSidebarOnRight
            ? (cursorInWindowDips.X >= ActualWidth - SidebarExpandedWidth - 8 && cursorInWindowDips.X <= ActualWidth)
            : (cursorInWindowDips.X >= 0 && cursorInWindowDips.X <= SidebarExpandedWidth + 8);
    }

    private bool ShouldKeepHoverSidebarOpen(Point cursorInWindowDips)
    {
        if (!IsSearchWinForeground())
            return false;

        if (_openContextMenus > 0 || _isDraggingTab)
            return true;

        bool overlayHasFocus = _sidebarOverlayWindow?.IsActive == true;
        if (overlayHasFocus &&
            (UrlBox.IsKeyboardFocusWithin || NewSpaceNameBox.IsKeyboardFocusWithin ||
             SyncDbUrlBox.IsKeyboardFocusWithin || SyncTokenBox.IsKeyboardFocusWithin ||
             NewSpacePanel.Visibility == Visibility.Visible ||
             SyncSettingsPanel.Visibility == Visibility.Visible))
            return true;

        return IsCursorInSidebarZone(cursorInWindowDips);
    }

    private void LeftEdgeTrigger_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_isSidebarPinnedOpen && !_isSidebarHoverExpanded && IsActive)
        {
            ShowHoverSidebarOverlay(activate: false);
        }
    }

    private void SidebarContainer_MouseEnter(object sender, MouseEventArgs e)
    {
        _sidebarHideTimer.Stop();
    }

    private void SidebarContainer_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
        {
            if (NativeWindowHelper.TryGetCursorPositionInDips(this, out var pt) && ShouldKeepHoverSidebarOpen(pt))
                return;

            _sidebarHideTimer.Stop();
            _sidebarHideTimer.Start();
        }
    }

    private void SidebarHideTimer_Tick(object? sender, EventArgs e)
    {
        _sidebarHideTimer.Stop();

        if (_isSidebarPinnedOpen || !_isSidebarHoverExpanded)
            return;

        if (NativeWindowHelper.TryGetCursorPositionInDips(this, out var pt) && ShouldKeepHoverSidebarOpen(pt))
            return;

        HideHoverSidebarOverlay();
    }

    private void CollapseHoverSidebarIfNeeded()
    {
        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
        {
            if (!NativeWindowHelper.TryGetCursorPositionInDips(this, out var pt) || !IsCursorInSidebarZone(pt))
            {
                HideHoverSidebarOverlay();
            }
        }
    }

    private void SidebarInput_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
        {
            _sidebarHideTimer.Stop();
            _sidebarHideTimer.Start();
        }
    }

    private void BodyGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_sidebarOverlayWindow?.IsVisible == true)
        {
            SyncOverlayWindowBounds(setFullWidth: true);
        }
    }

    private void Window_LocationChanged(object? sender, EventArgs e)
    {
        if (_sidebarOverlayWindow?.IsVisible == true)
        {
            SyncOverlayWindowBounds(setFullWidth: false);
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e) => ScheduleForegroundCheck();

    private void TabContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        _openContextMenus++;
        _sidebarHideTimer.Stop();
    }

    private void TabContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        _openContextMenus = Math.Max(0, _openContextMenus - 1);
        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded && !SidebarContainer.IsMouseOver)
        {
            _sidebarHideTimer.Stop();
            _sidebarHideTimer.Start();
        }
    }

    #endregion

    #region Atajos de Teclado y Eventos de UI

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

    private async void HandleShortcut(KeyEventArgs e)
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
                        OpenInSplitView(candidate);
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
                    if (index < _spaces.Count)
                    {
                        e.Handled = true;
                        await SwitchSpaceAsync(_spaces[index]);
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

        var ownerSpace = _spaces.FirstOrDefault(s => s.Id == tab.SpaceId) ?? _activeSpace;
        if (tab.IsPinned)
        {
            tab.IsPinned = false;
            ownerSpace.PinnedTabs.Remove(tab);
            ownerSpace.Tabs.Insert(0, tab);
        }
        else
        {
            tab.IsPinned = true;
            ownerSpace.Tabs.Remove(tab);
            ownerSpace.PinnedTabs.Add(tab);
        }

        ReindexSortOrders(ownerSpace);
        tab.Touch();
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
        var newSpace = new BrowserSpace(Guid.NewGuid().ToString("N"), name, icon, isolated, _spaces.Count);

        _spaces.Add(newSpace);
        ReindexSpaceSortOrders();
        NewSpacePanel.Visibility = Visibility.Collapsed;
        ScheduleStateSave();
        await SwitchSpaceAsync(newSpace);
    }

    #region Persistencia Local y Sincronización con Turso

    private void ReindexSpaceSortOrders()
    {
        for (int i = 0; i < _spaces.Count; i++)
            _spaces[i].SortOrder = i;
    }

    private static void ReindexSortOrders(BrowserSpace space)
    {
        for (int i = 0; i < space.PinnedTabs.Count; i++)
            space.PinnedTabs[i].SortOrder = i;

        for (int i = 0; i < space.Tabs.Count; i++)
            space.Tabs[i].SortOrder = i;
    }

    private void ScheduleStateSave()
    {
        if (_isRestoringState) return;
        _saveStateTimer.Stop();
        _saveStateTimer.Start();
    }

    private LocalAppState BuildLocalAppState()
    {
        ReindexSpaceSortOrders();

        var state = new LocalAppState
        {
            ActiveSpaceId = _activeSpace?.Id,
            AdBlockEnabled = _adBlockService.IsEnabled,
            IsWindowMaximized = _wasWindowMaximized,
            DeletedSpaces = _deletedSpaces.ToList(),
            DeletedTabs = _deletedTabs.ToList(),
            HiddenSelectorsByHost = _hiddenSelectorsByHost.ToDictionary(
                kv => kv.Key,
                kv => kv.Value.ToList(),
                StringComparer.OrdinalIgnoreCase),
            ForcedDarkHosts = _forcedDarkHosts.ToList(),
            Settings = _appSettings
        };

        foreach (var space in _spaces)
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

            foreach (var tab in space.PinnedTabs)
            {
                spaceDto.PinnedTabs.Add(new LocalTabState
                {
                    Id = tab.Id,
                    SpaceId = space.Id,
                    Title = tab.Title,
                    Url = tab.Url,
                    IsPinned = true,
                    IsNewTabPage = tab.IsNewTabPage,
                    SortOrder = tab.SortOrder,
                    UpdatedAt = tab.UpdatedAt
                });
            }

            foreach (var tab in space.Tabs)
            {
                spaceDto.Tabs.Add(new LocalTabState
                {
                    Id = tab.Id,
                    SpaceId = space.Id,
                    Title = tab.Title,
                    Url = tab.Url,
                    IsPinned = false,
                    IsNewTabPage = tab.IsNewTabPage,
                    SortOrder = tab.SortOrder,
                    UpdatedAt = tab.UpdatedAt
                });
            }

            state.Spaces.Add(spaceDto);
        }

        return state;
    }

    private void SaveLocalStateNow()
    {
        if (_isRestoringState || _spaces.Count == 0) return;
        _localStateService.SaveAppState(BuildLocalAppState());
    }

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
        _syncConfig.Enabled = SyncEnabledCheck.IsChecked == true;
        _syncConfig.DatabaseUrl = SyncDbUrlBox.Text.Trim();
        LocalStateService.SetAuthToken(_syncConfig, SyncTokenBox.Password);
        _localStateService.SaveSyncConfig(_syncConfig);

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
            var result = await _tursoSyncService.SyncAsync(_syncConfig, token, localSnapshot);

            if (result.Success)
            {
                _deletedSpaces.Clear();
                _deletedTabs.Clear();

                ApplySyncPullResult(result);

                _syncConfig.LastSyncUtc = result.SyncedAtMs;
                _localStateService.SaveSyncConfig(_syncConfig);
                SaveLocalStateNow();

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
        finally
        {
            _isSyncing = false;
        }
    }

    private void ApplySyncPullResult(SyncResult result)
    {
        // 1. Merge Spaces remotos (Last-Write-Wins)
        foreach (var remoteSpace in result.RemoteSpaces.OrderBy(s => s.SortOrder))
        {
            var existing = _spaces.FirstOrDefault(s => s.Id == remoteSpace.Id);
            if (existing == null)
            {
                _spaces.Add(new BrowserSpace(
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
                existing.IsIsolated = remoteSpace.IsIsolated;
                existing.SortOrder = remoteSpace.SortOrder;
                existing.UpdatedAt = remoteSpace.UpdatedAt;
                if (existing == _activeSpace)
                {
                    SpaceHeaderText.Text = existing.Name;
                    SpaceIsolationText.Text = $"· {existing.IsolationLabel}";
                }
            }
        }

        // 2. Merge PinnedTabs remotos (en modo lazy sin instanciar WebView2 hasta abrirlos)
        foreach (var remotePin in result.RemotePinnedTabs.OrderBy(t => t.SortOrder))
        {
            var ownerSpace = _spaces.FirstOrDefault(s => s.Id == remotePin.SpaceId);
            if (ownerSpace == null) continue;

            var existing = ownerSpace.PinnedTabs.FirstOrDefault(t => t.Id == remotePin.Id);
            if (existing == null)
            {
                ownerSpace.PinnedTabs.Add(CreateLazyRestoredTab(remotePin, ownerSpace.Id, isPinned: true));
            }
            else if (remotePin.UpdatedAt > existing.UpdatedAt)
            {
                existing.Title = remotePin.Title;
                existing.Url = remotePin.Url;
                existing.SortOrder = remotePin.SortOrder;
                existing.UpdatedAt = remotePin.UpdatedAt;
            }
        }

        // 3. Actualizar lista de pestañas abiertas en otros dispositivos (ej. Android)
        _remoteDeviceTabs.Clear();
        foreach (var rt in result.RemoteDeviceTabs.OrderByDescending(t => t.UpdatedAt))
        {
            _remoteDeviceTabs.Add(rt);
        }

        RemoteTabsSection.Visibility = _remoteDeviceTabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RemoteTabItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RemoteDeviceTab remoteTab) return;
        var targetSpace = _spaces.FirstOrDefault(s => s.Id == remoteTab.SpaceId) ?? _activeSpace;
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
            BtnSyncStatus.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#71717A"));
        }
    }

    #endregion

    #region Etapa 2.5: Hide Anything, Mini Reproductor/PiP, Darken Pages, Insignias Ctrl, Descargas y Configuración

    private static string? TryExtractHost(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host)
            ? uri.Host
            : null;
    }

    private async Task ApplyPageCustomizationsAsync(BrowserTab tab)
    {
        if (tab.WebView?.CoreWebView2 == null) return;
        string? host = TryExtractHost(tab.WebView.Source?.ToString() ?? tab.Url);
        if (string.IsNullOrWhiteSpace(host)) return;

        // 1. Hide Anything: inyectar selectores guardados para este host
        if (_hiddenSelectorsByHost.TryGetValue(host, out var selectors) && selectors.Count > 0)
        {
            string css = string.Join(", ", selectors) + " { display: none !important; }";
            string cssJson = JsonSerializer.Serialize(css);
            await tab.WebView.CoreWebView2.ExecuteScriptAsync($$"""
                (() => {
                    let s = document.getElementById('sw-hide-anything');
                    if (!s) {
                        s = document.createElement('style');
                        s.id = 'sw-hide-anything';
                        (document.head || document.documentElement).appendChild(s);
                    }
                    s.textContent = {{cssJson}};
                })();
                """);
        }

        // 2. Darken Pages: inyectar modo oscuro forzado si el host está activo
        if (_forcedDarkHosts.Contains(host))
        {
            await ApplyDarkenStyleToTabAsync(tab, enable: true);
        }
    }

    private async Task StartHideAnythingPickerAsync()
    {
        if (_activeTab is not { IsNewTabPage: false, WebView.CoreWebView2: not null })
            return;

        await _activeTab.WebView.CoreWebView2.ExecuteScriptAsync(HideAnythingPickerScript);
        _activeTab.WebView.Focus();
    }

    private async void MenuRestoreHiddenElements_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BrowserTab tab) return;
        string? host = TryExtractHost(tab.WebView?.Source?.ToString() ?? tab.Url);
        if (string.IsNullOrWhiteSpace(host)) return;

        if (_hiddenSelectorsByHost.Remove(host))
        {
            ScheduleStateSave();
        }

        if (tab.WebView?.CoreWebView2 != null)
        {
            await tab.WebView.CoreWebView2.ExecuteScriptAsync(
                "document.getElementById('sw-hide-anything')?.remove();");
        }
    }

    private async Task ApplyDarkenStyleToTabAsync(BrowserTab tab, bool enable)
    {
        if (tab.WebView?.CoreWebView2 == null) return;

        if (enable)
        {
            string cssJson = JsonSerializer.Serialize(DarkenPageCss);
            await tab.WebView.CoreWebView2.ExecuteScriptAsync($$"""
                (() => {
                    let s = document.getElementById('sw-darken-page');
                    if (!s) {
                        s = document.createElement('style');
                        s.id = 'sw-darken-page';
                        (document.head || document.documentElement).appendChild(s);
                    }
                    s.textContent = {{cssJson}};
                })();
                """);
        }
        else
        {
            await tab.WebView.CoreWebView2.ExecuteScriptAsync(
                "document.getElementById('sw-darken-page')?.remove();");
        }
    }

    private async Task ToggleForceDarkForTabAsync(BrowserTab? tab, bool? explicitState = null)
    {
        if (tab == null) return;
        string? host = TryExtractHost(tab.WebView?.Source?.ToString() ?? tab.Url);
        if (string.IsNullOrWhiteSpace(host)) return;

        bool enable = explicitState ?? !_forcedDarkHosts.Contains(host);
        if (enable)
            _forcedDarkHosts.Add(host);
        else
            _forcedDarkHosts.Remove(host);

        ScheduleStateSave();

        // Aplica inmediatamente en todas las pestañas abiertas de ese dominio
        foreach (var space in _spaces)
        {
            foreach (var t in space.PinnedTabs.Concat(space.Tabs))
            {
                if (t.WebView?.CoreWebView2 != null &&
                    string.Equals(TryExtractHost(t.WebView.Source?.ToString() ?? t.Url), host, StringComparison.OrdinalIgnoreCase))
                {
                    await ApplyDarkenStyleToTabAsync(t, enable);
                }
            }
        }
    }

    private async void MenuToggleForceDark_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab tab)
            await ToggleForceDarkForTabAsync(tab);
    }

    private void UpdateMiniPlayer()
    {
        // Busca primero una pestaña en segundo plano reproduciendo audio
        BrowserTab? bgPlaying = _spaces
            .SelectMany(s => s.PinnedTabs.Concat(s.Tabs))
            .FirstOrDefault(t => t != _activeTab && t.IsPlayingAudio && t.WebView?.CoreWebView2 != null);

        if (bgPlaying != null)
        {
            _miniPlayerTab = bgPlaying;
        }
        else if (_miniPlayerTab != null &&
                 (_miniPlayerTab == _activeTab || !_miniPlayerTab.IsPausedFromMiniPlayer || _miniPlayerTab.WebView?.CoreWebView2 == null))
        {
            _miniPlayerTab = null;
        }

        if (_miniPlayerTab != null)
        {
            MiniPlayerBorder.Visibility = Visibility.Visible;
            MiniPlayerTitle.Text = _miniPlayerTab.Title;
            BtnMiniPlayPause.Content = _miniPlayerTab.IsPlayingAudio ? "\uE769" : "\uE768";
            BtnMiniMute.Content = _miniPlayerTab.IsMuted ? "\uE74F" : "\uE767";
        }
        else
        {
            MiniPlayerBorder.Visibility = Visibility.Collapsed;
        }
    }

    private async void MiniPlayerTitle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_miniPlayerTab == null) return;
        var targetSpace = _spaces.FirstOrDefault(s => s.Id == _miniPlayerTab.SpaceId);
        if (targetSpace != null && targetSpace != _activeSpace)
            await SwitchSpaceAsync(targetSpace);

        await ActivateTabAsync(_miniPlayerTab);
    }

    private async void BtnMiniPlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_miniPlayerTab?.WebView?.CoreWebView2 == null) return;

        string res = await _miniPlayerTab.WebView.CoreWebView2.ExecuteScriptAsync(ToggleMediaPlayPauseScript);
        bool paused = res.Contains("paused", StringComparison.OrdinalIgnoreCase);
        _miniPlayerTab.IsPausedFromMiniPlayer = paused;
        BtnMiniPlayPause.Content = paused ? "\uE768" : "\uE769";
    }

    private async void BtnMiniPip_Click(object sender, RoutedEventArgs e)
    {
        await TogglePictureInPictureAsync(_miniPlayerTab);
    }

    private void BtnMiniMute_Click(object sender, RoutedEventArgs e)
    {
        if (_miniPlayerTab?.WebView?.CoreWebView2 == null) return;

        bool nextMuted = !_miniPlayerTab.WebView.CoreWebView2.IsMuted;
        _miniPlayerTab.WebView.CoreWebView2.IsMuted = nextMuted;
        _miniPlayerTab.IsMuted = nextMuted;
        BtnMiniMute.Content = nextMuted ? "\uE74F" : "\uE767";
    }

    private async Task TogglePictureInPictureAsync(BrowserTab? preferredTab = null)
    {
        var candidates = new List<BrowserTab>();
        if (preferredTab != null) candidates.Add(preferredTab);
        if (_activeTab != null && !candidates.Contains(_activeTab)) candidates.Add(_activeTab);
        if (_miniPlayerTab != null && !candidates.Contains(_miniPlayerTab)) candidates.Add(_miniPlayerTab);

        foreach (var playing in _spaces.SelectMany(s => s.PinnedTabs.Concat(s.Tabs)).Where(t => t.IsPlayingAudio))
        {
            if (!candidates.Contains(playing))
                candidates.Add(playing);
        }

        foreach (var tab in candidates)
        {
            if (tab.IsNewTabPage || tab.WebView?.CoreWebView2 == null) continue;
            string result = await tab.WebView.CoreWebView2.ExecuteScriptAsync(TogglePipScript);
            if (result.Contains("entered", StringComparison.OrdinalIgnoreCase) ||
                result.Contains("exited", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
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

        foreach (var space in _spaces)
        {
            foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
            {
                tab.ShortcutIndexBadge = string.Empty;
            }
        }
    }

    private static string? TryExtractAuthority(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Authority)
            ? uri.Authority
            : null;
    }

    private static bool IsPublicFaviconHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            return false;

        if (System.Net.IPAddress.TryParse(host, out _))
            return false;

        return host.Contains('.');
    }

    private async Task UpdateTabFaviconAsync(BrowserTab tab, bool preferLiveWebView = false)
    {
        string? url = tab.WebView?.Source?.ToString() ?? tab.Url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var pageUri) || string.IsNullOrWhiteSpace(pageUri.Host))
            return;

        string authority = pageUri.Authority;
        string host = pageUri.Host;

        if (_verifiedFaviconCache.TryGetValue(authority, out var verifiedCached))
        {
            tab.FaviconSource = verifiedCached;
            return;
        }

        if (!preferLiveWebView && tab.WebView?.CoreWebView2 == null &&
            _fallbackFaviconCache.TryGetValue(authority, out var fallbackCached))
        {
            tab.FaviconSource = fallbackCached;
        }

        // 1. Intentar desde WebView2 copiando el COMStream a MemoryStream
        if (tab.WebView?.CoreWebView2 != null)
        {
            try
            {
                using var stream = await tab.WebView.CoreWebView2.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (stream != null)
                {
                    if (stream.CanSeek)
                        stream.Position = 0;

                    using var ms = new MemoryStream();
                    await stream.CopyToAsync(ms);
                    if (ms.Length > 0)
                    {
                        var bmp = DecodeBitmapImage(ms.ToArray());
                        if (bmp != null)
                        {
                            _verifiedFaviconCache[authority] = bmp;
                            if (IsTabStillOnAuthority(tab, authority))
                                tab.FaviconSource = bmp;
                            return;
                        }
                    }
                }
            }
            catch
            {
                // Continúa a los fallbacks si GetFaviconAsync aún no tiene imagen
            }
        }

        // 2. Probar FaviconUri directo (incluyendo data:image/...;base64)
        string? faviconUri = tab.WebView?.CoreWebView2?.FaviconUri;
        if (!string.IsNullOrWhiteSpace(faviconUri))
        {
            if (faviconUri.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) &&
                !faviconUri.StartsWith("data:image/svg", StringComparison.OrdinalIgnoreCase))
            {
                int base64Idx = faviconUri.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
                if (base64Idx >= 0)
                {
                    try
                    {
                        byte[] dataBytes = Convert.FromBase64String(faviconUri[(base64Idx + 7)..]);
                        var dataBmp = DecodeBitmapImage(dataBytes);
                        if (dataBmp != null)
                        {
                            _verifiedFaviconCache[authority] = dataBmp;
                            if (IsTabStillOnAuthority(tab, authority))
                                tab.FaviconSource = dataBmp;
                            return;
                        }
                    }
                    catch
                    {
                        // Continúa a los siguientes fallbacks
                    }
                }
            }
            else if (Uri.TryCreate(faviconUri, UriKind.Absolute, out var fUri) &&
                     (fUri.Scheme == Uri.UriSchemeHttp || fUri.Scheme == Uri.UriSchemeHttps))
            {
                var directBmp = await TryFetchFaviconBitmapAsync(faviconUri);
                if (directBmp != null)
                {
                    _verifiedFaviconCache[authority] = directBmp;
                    if (IsTabStillOnAuthority(tab, authority))
                        tab.FaviconSource = directBmp;
                    return;
                }
            }
        }

        // 3. Probar /favicon.ico en el mismo origen (útil para localhost:puerto o sitios con FaviconUri SVG/WebP)
        if (pageUri.Scheme == Uri.UriSchemeHttp || pageUri.Scheme == Uri.UriSchemeHttps)
        {
            string originIcoUrl = $"{pageUri.Scheme}://{authority}/favicon.ico";
            var originBmp = await TryFetchFaviconBitmapAsync(originIcoUrl);
            if (originBmp != null)
            {
                _verifiedFaviconCache[authority] = originBmp;
                if (IsTabStillOnAuthority(tab, authority))
                    tab.FaviconSource = originBmp;
                return;
            }
        }

        // 4. Fallback externo para dominios públicos (sin contaminar _verifiedFaviconCache)
        if (!IsPublicFaviconHost(host))
            return;

        if (_fallbackFaviconCache.TryGetValue(authority, out var cachedFallback))
        {
            if (IsTabStillOnAuthority(tab, authority) && tab.FaviconSource == null)
                tab.FaviconSource = cachedFallback;
            return;
        }

        string[] externalFallbacks =
        {
            $"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(host)}&sz=32",
            $"https://icons.duckduckgo.com/ip3/{Uri.EscapeDataString(host)}.ico"
        };

        foreach (string candidateUrl in externalFallbacks)
        {
            var bmp = await TryFetchFaviconBitmapAsync(candidateUrl);
            if (bmp != null)
            {
                _fallbackFaviconCache[authority] = bmp;
                if (IsTabStillOnAuthority(tab, authority) && tab.FaviconSource == null)
                    tab.FaviconSource = bmp;
                return;
            }
        }
    }

    private static bool IsTabStillOnAuthority(BrowserTab tab, string expectedAuthority)
    {
        string? currentUrl = tab.WebView?.Source?.ToString() ?? tab.Url;
        string? currentAuthority = TryExtractAuthority(currentUrl);
        return string.Equals(currentAuthority, expectedAuthority, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<BitmapImage?> TryFetchFaviconBitmapAsync(string url)
    {
        try
        {
            byte[] bytes = await FaviconHttpClient.GetByteArrayAsync(url);
            return DecodeBitmapImage(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static BitmapImage? DecodeBitmapImage(byte[] bytes)
    {
        if (bytes.Length == 0) return null;
        try
        {
            using var ms = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap.PixelWidth > 0 && bitmap.PixelHeight > 0 ? bitmap : null;
        }
        catch
        {
            return null;
        }
    }

    private void HandleDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
    {
        // Desactiva el popup nativo de descargas de Chromium/Edge
        e.Handled = true;

        string downloadsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");
        Directory.CreateDirectory(downloadsDir);

        string suggestedName = Path.GetFileName(e.ResultFilePath);
        if (string.IsNullOrWhiteSpace(suggestedName))
            suggestedName = $"descarga_{DateTime.Now:yyyyMMdd_HHmmss}";

        string targetPath = EnsureUniqueFilePath(downloadsDir, suggestedName);
        e.ResultFilePath = targetPath;

        var op = e.DownloadOperation;
        var item = new DownloadItem
        {
            FileName = Path.GetFileName(targetPath),
            FullPath = targetPath,
            TotalBytes = op.TotalBytesToReceive.HasValue ? (long)op.TotalBytesToReceive.Value : 0,
            BytesReceived = op.BytesReceived,
            StatusText = "Descargando..."
        };

        _downloads.Insert(0, item);
        BtnDownloads.Visibility = Visibility.Visible;

        op.BytesReceivedChanged += (_, _) =>
        {
            _ = Dispatcher.BeginInvoke(() =>
            {
                item.BytesReceived = op.BytesReceived;
                if (op.TotalBytesToReceive.HasValue)
                    item.TotalBytes = (long)op.TotalBytesToReceive.Value;
            });
        };

        op.StateChanged += (_, _) =>
        {
            _ = Dispatcher.BeginInvoke(() =>
            {
                switch (op.State)
                {
                    case CoreWebView2DownloadState.Completed:
                        item.IsInProgress = false;
                        item.IsCompleted = true;
                        item.StatusText = "Completada";
                        break;
                    case CoreWebView2DownloadState.Interrupted:
                        item.IsInProgress = false;
                        item.StatusText = "Interrumpida";
                        break;
                }
            });
        };
    }

    private static string EnsureUniqueFilePath(string directory, string fileName)
    {
        string path = Path.Combine(directory, fileName);
        if (!File.Exists(path)) return path;

        string name = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        int counter = 1;
        while (File.Exists(path))
        {
            path = Path.Combine(directory, $"{name} ({counter++}){ext}");
        }
        return path;
    }

    private Rect GetMainWindowBoundsInDips()
    {
        Point topLeft = RootGrid.PointToScreen(new Point(0, 0));
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        return new Rect(
            topLeft.X / scaleX,
            topLeft.Y / scaleY,
            RootGrid.ActualWidth,
            RootGrid.ActualHeight);
    }

    private Rect GetWorkspaceBoundsInDips()
    {
        Point topLeft = WorkspaceGrid.PointToScreen(new Point(0, 0));
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        return new Rect(
            topLeft.X / scaleX,
            topLeft.Y / scaleY,
            Math.Max(460, WorkspaceGrid.ActualWidth),
            Math.Max(400, WorkspaceGrid.ActualHeight));
    }

    private void BtnDownloads_Click(object sender, RoutedEventArgs e)
    {
        if (_downloadsWindow != null)
        {
            _downloadsWindow.Activate();
            return;
        }

        _downloadsWindow = new DownloadsWindow(this, GetMainWindowBoundsInDips(), _downloads);
        _downloadsWindow.Closed += (_, _) => _downloadsWindow = null;
        _downloadsWindow.Show();
    }

    private void BtnSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsWindow();

    private void OpenSettingsWindow()
    {
        if (_settingsWindow != null)
        {
            _settingsWindow.Activate();
            return;
        }

        if (!_isSidebarPinnedOpen && _isSidebarHoverExpanded)
            HideHoverSidebarOverlay(immediate: true);

        string? activeHost = TryExtractHost(_activeTab?.WebView?.Source?.ToString() ?? _activeTab?.Url);
        bool isDark = activeHost != null && _forcedDarkHosts.Contains(activeHost);

        _settingsWindow = new SettingsWindow(
            this,
            GetMainWindowBoundsInDips(),
            _appSettings,
            activeHost,
            isDark,
            updated => ApplySettings(updated, persist: true),
            forceDark => _ = ToggleForceDarkForTabAsync(_activeTab, forceDark));

        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.ShowDialog();
    }

    private void ApplySettings(AppSettings settings, bool persist)
    {
        _appSettings = settings;

        // 1. Densidad de pestañas y Pins
        bool spacious = string.Equals(settings.TabDensity, "Spacious", StringComparison.OrdinalIgnoreCase);
        Resources["TabRowMargin"] = spacious ? new Thickness(10, 10, 10, 10) : new Thickness(8, 6, 8, 6);
        Resources["PinTileWidth"] = spacious ? 50.0 : 42.0;
        Resources["PinTileHeight"] = spacious ? 44.0 : 38.0;

        // 2. Iconos de pestañas y Pins (Letras vs Favicons)
        bool useFavicons = string.Equals(settings.TabIconMode, "Favicons", StringComparison.OrdinalIgnoreCase);
        foreach (var space in _spaces)
        {
            foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
            {
                tab.UseFavicon = useFavicons;
                if (useFavicons && tab.FaviconSource == null && !tab.IsNewTabPage)
                    _ = UpdateTabFaviconAsync(tab);
            }
        }

        // 3. Posición de la barra lateral (Izquierda vs Derecha)
        ApplySidebarPosition();

        // 4. Estilo de vista web (Tarjeta redondeada vs Borde a borde)
        ApplyWebViewStyle();

        if (persist)
            ScheduleStateSave();
    }

    private void ApplySidebarPosition()
    {
        bool right = IsSidebarOnRight;

        if (right)
        {
            BodyCol0.Width = GridLength.Auto;
            BodyCol1.Width = new GridLength(1, GridUnitType.Star);
            BodyCol2.Width = _isSidebarPinnedOpen ? new GridLength(0) : new GridLength(8);
            BodyCol3.Width = GridLength.Auto;

            Grid.SetColumn(AiPanelContainer, 0);
            Grid.SetColumn(WorkspaceGrid, 1);
            Grid.SetColumn(LeftEdgeTrigger, 2);
            Grid.SetColumn(SidebarContainer, 3);

            SidebarPanel.HorizontalAlignment = HorizontalAlignment.Right;
            AiCardBorder.HorizontalAlignment = HorizontalAlignment.Left;
            AiCardBorder.Margin = new Thickness(8, 0, 0, 8);
        }
        else
        {
            BodyCol0.Width = GridLength.Auto;
            BodyCol1.Width = _isSidebarPinnedOpen ? new GridLength(0) : new GridLength(8);
            BodyCol2.Width = new GridLength(1, GridUnitType.Star);
            BodyCol3.Width = GridLength.Auto;

            Grid.SetColumn(SidebarContainer, 0);
            Grid.SetColumn(LeftEdgeTrigger, 1);
            Grid.SetColumn(WorkspaceGrid, 2);
            Grid.SetColumn(AiPanelContainer, 3);

            SidebarPanel.HorizontalAlignment = HorizontalAlignment.Left;
            AiCardBorder.HorizontalAlignment = HorizontalAlignment.Right;
            AiCardBorder.Margin = new Thickness(0, 0, 8, 8);
        }

        if (_sidebarOverlayWindow?.IsVisible == true)
            SyncOverlayWindowBounds(setFullWidth: true);
    }

    private void ApplyWebViewStyle()
    {
        bool edgeToEdge = IsEdgeToEdgeActive;

        if (edgeToEdge)
        {
            WorkspaceGrid.Margin = new Thickness(0);
            WebCardBorder.CornerRadius = new CornerRadius(0);
            WebCardBorder.BorderThickness = new Thickness(0);
            WebViewHostGrid.Margin = new Thickness(0);
            NewTabOverlay.Margin = new Thickness(0);
            NewTabOverlay.CornerRadius = new CornerRadius(0);
            SplitCardBorder.CornerRadius = new CornerRadius(0);
            SplitCardBorder.BorderThickness = new Thickness(0);
        }
        else
        {
            WorkspaceGrid.Margin = IsSidebarOnRight
                ? new Thickness(8, 0, 0, 8)
                : new Thickness(0, 0, 8, 8);
            WebCardBorder.CornerRadius = new CornerRadius(12);
            WebCardBorder.BorderThickness = new Thickness(1);
            WebViewHostGrid.Margin = new Thickness(1);
            NewTabOverlay.Margin = new Thickness(1);
            NewTabOverlay.CornerRadius = new CornerRadius(11);
            SplitCardBorder.CornerRadius = new CornerRadius(12);
            SplitCardBorder.BorderThickness = new Thickness(1);
        }

        RefreshSplitAndPrimaryRoundedRegions();

        if (_settingsWindow != null)
            _settingsWindow.UpdateBounds(GetMainWindowBoundsInDips());
    }

    #endregion

    // Controles de ventana (disparan animaciones nativas DWM de Windows 11)
    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => NativeWindowHelper.MinimizeWindow(this);

    private void BtnMaximize_Click(object sender, RoutedEventArgs e) => NativeWindowHelper.ToggleMaximizeWindow(this);

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        bool isMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Maximized || WindowState == WindowState.Normal)
        {
            _wasWindowMaximized = isMaximized;
            ScheduleStateSave();
        }

        BtnMaximize.Content = isMaximized ? "\uE923" : "\uE922";
        BtnMaximize.ToolTip = isMaximized ? "Restaurar" : "Maximizar";

        var chrome = WindowChrome.GetWindowChrome(this);
        if (chrome != null)
            chrome.ResizeBorderThickness = isMaximized ? new Thickness(0) : new Thickness(6);

        if (!_isSidebarPinnedOpen && WindowState != WindowState.Minimized && !_edgePollTimer.IsEnabled)
            _edgePollTimer.Start();

        ApplyWebViewStyle();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _hibernationTimer.Stop();
        _sidebarHideTimer.Stop();
        _edgePollTimer.Stop();
        _saveStateTimer.Stop();
        _autoSyncTimer.Stop();
        _ctrlHoldTimer.Stop();

        SaveLocalStateNow();
        _tursoSyncService.Dispose();

        _downloadsWindow?.Close();
        _settingsWindow?.Close();

        if (_sidebarOverlayWindow != null)
        {
            EnsureSidebarParentedTo(SidebarContainer);
            _sidebarOverlayWindow.Close();
            _sidebarOverlayWindow = null;
        }
        _activeGlanceWindow?.Close();

        if (_aiWebView != null)
        {
            _aiWebView.SizeChanged -= AiWebView_SizeChanged;
            _aiWebView.KeyDown -= TabWebView_KeyDown;
            AiWebViewHostGrid.Children.Remove(_aiWebView);
            _aiWebView.Dispose();
            _aiWebView = null;
        }

        foreach (var space in _spaces)
        {
            foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
            {
                if (tab.WebView != null)
                {
                    tab.WebView.KeyDown -= TabWebView_KeyDown;
                    tab.WebView.KeyUp -= Window_PreviewKeyUp;
                    tab.WebView.SizeChanged -= TabWebView_SizeChanged;
                    if (tab.WebView.Parent is Panel parent)
                        parent.Children.Remove(tab.WebView);
                    tab.WebView.Dispose();
                    tab.WebView = null;
                }
            }
        }
    }

    #endregion
}
