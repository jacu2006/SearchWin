using System.Text.RegularExpressions;

namespace SearchWin.Services;

internal static class PageScripts
{
    internal const string DocumentHookScript = """
        (() => {
            if (window !== window.top || window.__searchWinHooked) return;
            const send = window.chrome.webview.postMessage.bind(window.chrome.webview);
            const asString = String;
            const encode = JSON.stringify;
            const listen = document.addEventListener.bind(document);
            const sendAction = (type, value) => send(encode({
                __proto__: null, type, value, key: '__BRIDGE_KEY__'
            }));
            window.__swStartPicker = () => { __PICKER__ };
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
                if (!e.isTrusted || !e.shiftKey) return;
                const link = e.target && e.target.closest ? e.target.closest('a[href]') : null;
                if (!link || !link.href) return;
                if (!/^https?:/i.test(link.href)) return;
                e.preventDefault();
                e.stopPropagation();
                try {
                    sendAction('glance', asString(link.href));
                } catch {}
            }, true);
        })();
        """;

    internal const string ReaderModeScript = """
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

    internal const string HideAnythingPickerScript = """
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
                        .filter(c => c.length > 2 && /^[a-zA-Z_][a-zA-Z0-9_-]*$/.test(c))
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
                if (!e.isTrusted) return;
                e.preventDefault();
                e.stopPropagation();
                const target = hovered || e.target;
                cleanup();
                if (!target || target === document.body || target === document.documentElement) return;
                const selector = buildSelector(target);
                if (!selector) return;
                sendAction('hideElement', asString(selector));
            };

            const onKeyDown = (e) => {
                if (e.isTrusted && e.key === 'Escape') {
                    sendAction('cancelPicker', '');
                    e.preventDefault();
                    e.stopPropagation();
                    cleanup();
                }
            };

            window.__swCancelHidePicker = cleanup;
            document.addEventListener('mousemove', onMove, true);
            listen('click', onClick, true);
            document.addEventListener('keydown', onKeyDown, true);
        })();
        """;

    internal const string TogglePipScript = """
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

    internal const string ToggleMediaPlayPauseScript = """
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
    internal const string DarkenPageCss =
        "html { background-color: #FFFFFF !important; filter: invert(0.92) hue-rotate(180deg) !important; } " +
        "img, video, picture, canvas, iframe { filter: invert(1) hue-rotate(180deg) !important; }";

    private static readonly Regex SafeSelector = new(
        @"\A(?:#[a-zA-Z_][\w-]*|[a-z][a-z0-9-]*(?:\.[a-zA-Z_][\w-]*){1,2}|[a-z][a-z0-9-]*:nth-of-type\([1-9][0-9]*\))(?: > [a-z][a-z0-9-]*:nth-of-type\([1-9][0-9]*\))*\z",
        RegexOptions.NonBacktracking);
    internal static bool IsSafeSelector(string? value) => value is { Length: > 0 and <= 1024 } && SafeSelector.IsMatch(value);
}
