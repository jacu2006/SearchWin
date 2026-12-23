using System.IO;
using Microsoft.Web.WebView2.Core;
using SearchWin.Models;

namespace SearchWin.Services;

internal sealed class WebViewEnvironmentProvider
{
    private readonly string _baseProfileDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SearchWin");

    // Cache de entornos WebView2 por clave ("shared" o el ID del Space aislado)
    private readonly Dictionary<string, Task<CoreWebView2Environment>> _environments = new();

    internal Task<CoreWebView2Environment> GetEnvironmentForSpaceAsync(BrowserSpace space)
    {
        string envKey = space.IsIsolated ? $"space_{space.Id}" : "shared";
        return GetEnvironmentByKeyAsync(envKey, space.IsIsolated ? space.Id : null);
    }

    internal Task<CoreWebView2Environment> GetSharedAsync() => GetEnvironmentByKeyAsync("shared");

    private Task<CoreWebView2Environment> GetEnvironmentByKeyAsync(string envKey, string? isolatedSpaceId = null)
    {
        if (!_environments.TryGetValue(envKey, out var envTask) || envTask.IsFaulted || envTask.IsCanceled)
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

    internal IEnumerable<CoreWebView2Environment> Ready =>
        _environments.Values.Where(t => t.IsCompletedSuccessfully).Select(t => t.Result);

    internal void Forget(BrowserSpace space) => _environments.Remove($"space_{space.Id}");
}
