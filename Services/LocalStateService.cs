using System.IO;
using System.Text.Json;
using SearchWin.Helpers;
using SearchWin.Models;

namespace SearchWin.Services;

public sealed class LocalStateService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _baseDir;
    private readonly string _statePath;
    private readonly string _syncConfigPath;

    public LocalStateService(string? baseDir = null)
    {
        _baseDir = baseDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SearchWin");
        _statePath = Path.Combine(_baseDir, "state.json");
        _syncConfigPath = Path.Combine(_baseDir, "sync_config.json");
    }

    public event Action<string>? Warning;
    private readonly HashSet<string> _unreadable = new();
    private readonly HashSet<string> _reported = new();

    public LocalAppState? LoadAppState() => Load<LocalAppState>(_statePath, state =>
        state.Spaces is { Count: > 0 } && state.Spaces.All(s => s != null &&
            IsSafeSpaceId(s.Id) && s.Tabs != null && s.PinnedTabs != null &&
            s.Tabs.Concat(s.PinnedTabs).All(t => t?.Url != null)) &&
        state.DeletedSpaces?.All(d => d != null) == true && state.DeletedTabs?.All(d => d != null) == true &&
        state.ForcedDarkHosts != null && state.HiddenSelectorsByHost?.Values.All(v => v != null) == true);

    public static bool IsSafeSpaceId(string? id) => id is { Length: > 0 and <= 128 }
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private Task<bool> _lastSave = Task.FromResult(true);
    private readonly object _writeLock = new();
    private readonly object _queueLock = new();
    private const string ProtectedPrefix = "SW-DPAPI-1:";

    public Task<bool> SaveAppStateAsync(LocalAppState snapshot)
    {
        lock (_queueLock)
        {
            _lastSave = _lastSave.ContinueWith(_ => SaveAppState(snapshot), TaskScheduler.Default);
            return _lastSave;
        }
    }

    public bool SaveAppState(LocalAppState state)
    {
        lock (_writeLock) return Save(_statePath, state);
    }

    private static string ProtectState(string json)
    {
        string encrypted = NativeWindowHelper.ProtectStringForCurrentUser(json);
        if (encrypted.Length == 0) throw new IOException("Windows no pudo proteger la sesión.");
        return JsonSerializer.Serialize(ProtectedPrefix + encrypted);
    }

    private static string ReadState(string content)
    {
        if (!content.StartsWith("\"" + ProtectedPrefix, StringComparison.Ordinal)) return content;
        string payload = JsonSerializer.Deserialize<string>(content)!;
        return NativeWindowHelper.UnprotectStringForCurrentUser(payload[ProtectedPrefix.Length..]);
    }

    public SyncConfig LoadSyncConfig()
    {
        var config = Load<SyncConfig>(_syncConfigPath, c => c.DatabaseUrl != null &&
            c.EncryptedAuthToken != null && c.LastSyncUtc is >= 0 and <= 253402300799999) ?? new();

        bool needsSave = false;
        if (string.IsNullOrWhiteSpace(config.DeviceId))
        {
            config.DeviceId = $"win-{Guid.NewGuid():N}";
            needsSave = true;
        }

        if (string.IsNullOrWhiteSpace(config.DeviceName))
        {
            config.DeviceName = Environment.MachineName;
            needsSave = true;
        }

        if (needsSave)
            SaveSyncConfig(config);

        return config;
    }

    public bool SaveSyncConfig(SyncConfig config)
    {
        lock (_writeLock) return Save(_syncConfigPath, config);
    }

    private T? Load<T>(string path, Func<T, bool> validate) where T : class
    {
        foreach (string candidate in new[] { path, path + ".bak" })
        {
            try
            {
                string content = File.ReadAllText(candidate);
                var data = JsonSerializer.Deserialize<T>(path == _statePath ? ReadState(content) : content, JsonOptions);
                if (data == null || !validate(data)) throw new JsonException();
                if (candidate != path)
                    Warning?.Invoke($"Se recuperó {Path.GetFileName(path)} desde la copia de seguridad.");
                return data;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _unreadable.Add(candidate);
            }
        }

        if (_unreadable.Contains(path) || _unreadable.Contains(path + ".bak"))
            Warning?.Invoke($"No se pudo recuperar {Path.GetFileName(path)}. Se conservarán los archivos originales.");
        return null;
    }

    private static bool NeedsProtection(string path)
    {
        using var reader = File.OpenText(path);
        Span<char> start = stackalloc char[ProtectedPrefix.Length + 1];
        return reader.ReadBlock(start) != start.Length || !start.SequenceEqual("\"" + ProtectedPrefix);
    }

    private static void ProtectExistingFile(string path)
    {
        string content = File.ReadAllText(path);
        if (content.Length == 0) return;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, ProtectState(content));
            File.Replace(temp, path, null);
        }
        finally { File.Delete(temp); }
    }

    private bool Save<T>(string path, T data)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(_baseDir);
            if (path == _statePath && File.Exists(path + ".bak") && NeedsProtection(path + ".bak"))
                ProtectExistingFile(path + ".bak");
            string json = JsonSerializer.Serialize(data, JsonOptions);
            File.WriteAllText(temp, path == _statePath ? ProtectState(json) : json);
            if (File.Exists(path))
            {
                // Nunca sustituir la copia válida por un archivo que falló al cargar.
                string backup = _unreadable.Contains(path) || _unreadable.Contains(path + ".bak")
                    ? path + "." + Guid.NewGuid().ToString("N") + ".recovery" : path + ".bak";
                if (path == _statePath && NeedsProtection(path))
                {
                    // La primera rotación también debe proteger el JSON de la versión anterior.
                    ProtectExistingFile(path);
                }
                File.Replace(temp, path, backup);
            }
            else File.Move(temp, path);
            _unreadable.Remove(path);
            _unreadable.Remove(path + ".bak");
            _reported.Remove(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            if (_reported.Add(path))
                Warning?.Invoke($"No se pudo guardar {Path.GetFileName(path)}. Revisa los permisos y el espacio disponible. ({ex.GetType().Name})");
            return false;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("No se pudo retirar el archivo temporal: {0}", ex.GetType().Name);
            }
        }
    }

    public static string GetDecryptedAuthToken(SyncConfig config)
        => NativeWindowHelper.UnprotectStringForCurrentUser(config.EncryptedAuthToken);

    public static void SetAuthToken(SyncConfig config, string plainToken)
        => config.EncryptedAuthToken = NativeWindowHelper.ProtectStringForCurrentUser(plainToken.Trim());
}
