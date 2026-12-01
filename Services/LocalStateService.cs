using System.IO;
using System.Text.Json;
using SearchWin.Helpers;
using SearchWin.Models;

namespace SearchWin.Services;

public sealed class LocalStateService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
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

    public LocalAppState? LoadAppState()
    {
        try
        {
            if (!File.Exists(_statePath))
                return null;

            string json = File.ReadAllText(_statePath);
            return JsonSerializer.Deserialize<LocalAppState>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void SaveAppState(LocalAppState state)
    {
        try
        {
            Directory.CreateDirectory(_baseDir);
            string json = JsonSerializer.Serialize(state, JsonOptions);
            WriteFileAtomically(_statePath, json);
        }
        catch
        {
            // Ignora fallos transitorios de E/S en disco para no bloquear la UI
        }
    }

    public SyncConfig LoadSyncConfig()
    {
        SyncConfig? config = null;
        try
        {
            if (File.Exists(_syncConfigPath))
            {
                string json = File.ReadAllText(_syncConfigPath);
                config = JsonSerializer.Deserialize<SyncConfig>(json, JsonOptions);
            }
        }
        catch
        {
            config = null;
        }

        config ??= new SyncConfig();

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

    public void SaveSyncConfig(SyncConfig config)
    {
        try
        {
            Directory.CreateDirectory(_baseDir);
            string json = JsonSerializer.Serialize(config, JsonOptions);
            WriteFileAtomically(_syncConfigPath, json);
        }
        catch
        {
            // Ignora fallos transitorios de E/S en disco
        }
    }

    public static string GetDecryptedAuthToken(SyncConfig config)
        => NativeWindowHelper.UnprotectStringForCurrentUser(config.EncryptedAuthToken);

    public static void SetAuthToken(SyncConfig config, string plainToken)
        => config.EncryptedAuthToken = NativeWindowHelper.ProtectStringForCurrentUser(plainToken.Trim());

    private static void WriteFileAtomically(string path, string content)
    {
        string tempPath = path + ".tmp";
        File.WriteAllText(tempPath, content);
        File.Move(tempPath, path, overwrite: true);
    }
}
