namespace SearchWin.Services;

public sealed class AdBlockService
{
    private static readonly HashSet<string> BlockedDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "doubleclick.net",
        "googlesyndication.com",
        "googleadservices.com",
        "google-analytics.com",
        "googletagmanager.com",
        "adservice.google.com",
        "pagead2.googlesyndication.com",
        "facebook.net",
        "connect.facebook.net",
        "pixel.facebook.com",
        "taboola.com",
        "outbrain.com",
        "scorecardresearch.com",
        "quantserve.com",
        "criteo.com",
        "criteo.net",
        "adsrvr.org",
        "pubmatic.com",
        "rubiconproject.com",
        "openx.net",
        "adnxs.com",
        "amazon-adsystem.com",
        "hotjar.com",
        "mixpanel.com",
        "segment.io",
        "segment.com",
        "amplitude.com",
        "sentry.io",
        "clarity.ms",
        "bing.com",
        "bat.bing.com",
        "ads.twitter.com",
        "analytics.twitter.com",
        "ads.tiktok.com",
        "analytics.tiktok.com",
        "adform.net",
        "casalemedia.com",
        "demdex.net",
        "omtrdc.net"
    };

    // Solo bloquear subdominios de tracking conocidos en bing.com (evita bloquear bing.com completo)
    private static readonly HashSet<string> ExactOnlyExclusions = new(StringComparer.OrdinalIgnoreCase)
    {
        "bing.com"
    };

    private static readonly HashSet<string> ExactTrackingParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid",
        "gclid",
        "mc_cid",
        "mc_eid",
        "si",
        "igsh"
    };

    public bool IsEnabled { get; set; } = true;

    public bool ShouldBlock(Uri? uri)
    {
        if (!IsEnabled || uri == null || !uri.IsAbsoluteUri)
            return false;

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        string host = uri.Host;
        if (string.IsNullOrEmpty(host))
            return false;

        if (BlockedDomains.Contains(host) && !ExactOnlyExclusions.Contains(host))
            return true;

        int dotIndex = host.IndexOf('.');
        while (dotIndex >= 0 && dotIndex + 1 < host.Length)
        {
            string parent = host[(dotIndex + 1)..];
            if (BlockedDomains.Contains(parent) && !ExactOnlyExclusions.Contains(parent))
                return true;

            dotIndex = host.IndexOf('.', dotIndex + 1);
        }

        return false;
    }

    public static string StripTrackingParameters(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Query))
            return rawUrl;

        string query = uri.Query.TrimStart('?');
        if (string.IsNullOrEmpty(query))
            return rawUrl;

        string[] parts = query.Split('&', StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(parts.Length);
        bool removedAny = false;

        foreach (string part in parts)
        {
            int eq = part.IndexOf('=');
            string key = Uri.UnescapeDataString(eq >= 0 ? part[..eq] : part);

            if (key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) || ExactTrackingParams.Contains(key))
            {
                removedAny = true;
                continue;
            }

            kept.Add(part);
        }

        if (!removedAny)
            return rawUrl;

        var builder = new UriBuilder(uri)
        {
            Query = kept.Count > 0 ? string.Join("&", kept) : string.Empty
        };

        return builder.Uri.AbsoluteUri;
    }
}
