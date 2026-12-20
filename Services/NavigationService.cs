namespace SearchWin.Services;

internal static class NavigationService
{
    internal static string Resolve(string input, string searchEngine)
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
            resolved = searchEngine switch
            {
                "Google" => $"https://www.google.com/search?q={encoded}",
                "Brave" => $"https://search.brave.com/search?q={encoded}",
                "Startpage" => $"https://www.startpage.com/do/search?q={encoded}",
                _ => $"https://duckduckgo.com/?q={encoded}"
            };
        }

        return AdBlockService.StripTrackingParameters(resolved);
    }
}
