using Microsoft.Web.WebView2.Core;

namespace SearchWin.Services;

// Una instancia por WebView. No se inspeccionan ni se guardan valores de campos.
internal sealed class PageActivity
{
    internal const string Install = """
        (() => {
          let dirty = false;
          for (const name of ['input','change','compositionstart'])
            addEventListener(name, e => {
              if (!e.target?.matches?.('input[type=range],input[type=button]')) dirty = true;
            }, true);
          Object.defineProperty(window, '__searchWinIdle', { value: () => {
            if (dirty) return -1;
            if (document.pictureInPictureElement) return -2;
            if (document.fullscreenElement) return -3;
            if (Array.from(document.querySelectorAll('video,audio')).some(m => !m.paused && !m.ended || m.srcObject?.active))
              return -4;
            return Math.max(0, Math.round(scrollY));
          }});
        })();
        """;

    // Las páginas dinámicas pueden crecer después de NavigationCompleted.
    // Nunca desplazar la página si el usuario ya empezó a interactuar.
    internal static string RestorePosition(int y) => $$"""
        (() => {
          const url = location.href, target = {{Math.Max(0, y)}}, abort = new AbortController();
          const stop = () => abort.abort();
          for (const event of ['wheel','pointerdown','touchstart','keydown','pagehide'])
            addEventListener(event, stop, {capture:true, passive:true, signal:abort.signal});
          let tries = 0;
          function restore() {
            if (abort.signal.aborted || location.href !== url) return stop();
            if (document.scrollingElement?.scrollHeight >= target + innerHeight || ++tries >= 16) {
              scrollTo(0, target);
              stop();
            } else setTimeout(restore, 200);
          }
          restore();
        })();
        """;

    private readonly HashSet<CoreWebView2Frame> _frames = new();
    private bool _capture;
    private bool _edited;
    private bool _loading = true;
    internal bool CanReload { get; private set; } = true;
    internal long Revision { get; private set; }

    internal PageActivity(CoreWebView2 core)
    {
        core.NavigationStarting += (_, e) =>
        {
            _loading = true;
            if (!e.IsRedirected) CanReload = true;
            Revision++;
        };
        core.WebResourceRequested += (_, e) =>
        {
            if (e.ResourceContext == CoreWebView2WebResourceContext.Document &&
                !string.Equals(e.Request.Method, "GET", StringComparison.OrdinalIgnoreCase))
                CanReload = false;
        };
        core.ContentLoading += (_, _) =>
        {
            _capture = false;
            _edited = false;
        };
        core.NavigationCompleted += (_, e) => _loading = !e.IsSuccess;
        core.PermissionRequested += (_, e) =>
        {
            if (e.PermissionKind is CoreWebView2PermissionKind.Camera or CoreWebView2PermissionKind.Microphone)
            {
                _capture = true;
                Revision++;
            }
        };
        core.FrameCreated += (_, e) =>
        {
            var frame = e.Frame;
            _frames.Add(frame);
            Revision++;
            frame.Destroyed += (_, _) => { _frames.Remove(frame); Revision++; };
        };
    }

    internal string? Protection => _capture ? "Cámara o micrófono" : _loading ? "Carga pendiente o fallida" :
        _edited ? Describe(-1) : null;
    internal bool Busy => Protection != null;
    internal string? LastReason { get; private set; }

    internal static string? Describe(int result) => result switch
    {
        -1 => "Formulario editado",
        -2 => "Vídeo flotante",
        -3 => "Pantalla completa",
        -4 => "Multimedia activa",
        < 0 => "Marco sin verificar",
        _ => null
    };

    internal async Task<int?> GetIdleScrollAsync(CoreWebView2 core)
    {
        if (Busy) return null;
        LastReason = "Página sin verificar";
        var revision = Revision;
        var checks = _frames.Select(f => f.ExecuteScriptAsync("frames.length ? -5 : window.__searchWinIdle?.()"));
        var results = await Task.WhenAll(checks).WaitAsync(TimeSpan.FromSeconds(2));
        foreach (var result in results)
        {
            if (!int.TryParse(result, out int code)) return null;
            if (Describe(code) is { } reason)
            {
                LastReason = reason;
                return null;
            }
        }
        var value = await core.ExecuteScriptAsync("window.__searchWinIdle?.()").WaitAsync(TimeSpan.FromSeconds(2));
        if (!int.TryParse(value, out int y)) return null;
        // La marca de edición del documento principal dura hasta cambiar de documento.
        // Evitar despertar el motor con la misma consulta en cada barrido.
        if (revision == Revision && y == -1) _edited = true;
        LastReason = Describe(y);
        return LastReason == null ? y : null;
    }
}
