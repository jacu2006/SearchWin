using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SearchWin.Models;

namespace SearchWin.Services;

public sealed class TursoSyncService : IDisposable
{
    private readonly HttpClient _httpClient;
    private string? _schemaEnsuredForUrl;
    private string? _lastEndpoint;
    private Dictionary<string, long> _sentSpaces = new();
    private Dictionary<string, long> _sentTabs = new();

    private static readonly string[] SchemaStatements =
    {
        """
        CREATE TABLE IF NOT EXISTS spaces (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            icon TEXT NOT NULL,
            sort_order INTEGER DEFAULT 0,
            is_isolated INTEGER DEFAULT 0,
            updated_at INTEGER NOT NULL,
            deleted_at INTEGER
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS tabs (
            id TEXT PRIMARY KEY,
            space_id TEXT NOT NULL,
            device_id TEXT NOT NULL,
            url TEXT NOT NULL,
            title TEXT NOT NULL,
            favicon_url TEXT,
            is_pinned INTEGER DEFAULT 0,
            sort_order INTEGER DEFAULT 0,
            updated_at INTEGER NOT NULL,
            deleted_at INTEGER,
            FOREIGN KEY (space_id) REFERENCES spaces(id) ON DELETE CASCADE
        );
        """,
        "CREATE INDEX IF NOT EXISTS idx_tabs_space ON tabs(space_id, deleted_at);",
        "CREATE INDEX IF NOT EXISTS idx_tabs_updated ON tabs(updated_at);",
        "CREATE INDEX IF NOT EXISTS idx_spaces_updated ON spaces(updated_at);"
    };

    public TursoSyncService(HttpMessageHandler? handler = null)
    {
        _httpClient = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
    }

    public static string NormalizePipelineUrl(string rawUrl)
    {
        string url = rawUrl.Trim();
        if (url.StartsWith("libsql://", StringComparison.OrdinalIgnoreCase))
            url = "https://" + url[9..];
        else if (!url.Contains("://"))
            url = "https://" + url;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return string.Empty;

        string endpoint = uri.AbsoluteUri.TrimEnd('/');
        return endpoint.EndsWith("/v2/pipeline", StringComparison.OrdinalIgnoreCase)
            ? endpoint : endpoint + "/v2/pipeline";
    }

    public async Task<(bool Ok, string Message)> EnsureSchemaAsync(
        string databaseUrl, string authToken, CancellationToken ct = default)
    {
        string pipelineUrl = NormalizePipelineUrl(databaseUrl);
        if (string.IsNullOrEmpty(pipelineUrl) || string.IsNullOrWhiteSpace(authToken))
            return (false, "Turso requiere una URL HTTPS válida y un token.");

        var statements = SchemaStatements.Select(sql => (sql, Array.Empty<object?>())).ToList();
        var (ok, schema, error) = await ExecutePipelineAsync(pipelineUrl, authToken, statements, ct);
        schema?.Dispose();
        if (ok)
        {
            _schemaEnsuredForUrl = pipelineUrl;
            return (true, "Esquema verificado");
        }

        return (false, error ?? "Error al inicializar esquema en Turso.");
    }

    public async Task<SyncResult> SyncAsync(
        SyncConfig config, string authToken, LocalAppState localState, CancellationToken ct = default,
        IReadOnlyList<RemoteDeviceTab>? displayedTabs = null)
    {
        string pipelineUrl = NormalizePipelineUrl(config.DatabaseUrl);
        if (string.IsNullOrEmpty(pipelineUrl) || string.IsNullOrWhiteSpace(authToken))
        {
            return new SyncResult { Success = false, Message = "Turso requiere una URL HTTPS válida y un token." };
        }

        if (_schemaEnsuredForUrl != pipelineUrl)
        {
            var schemaRes = await EnsureSchemaAsync(pipelineUrl, authToken, ct);
            if (!schemaRes.Ok)
            {
                return new SyncResult { Success = false, Message = schemaRes.Message };
            }
        }

        var statements = new List<(string Sql, object?[] Args)>();

        // Las marcas se confirman solo después de validar la respuesta completa.
        bool incremental = pipelineUrl == _lastEndpoint;
        var spaceVersions = new Dictionary<string, long>();
        var tabVersions = new Dictionary<string, long>();

        // 1. Push Spaces (Last-Write-Wins)
        foreach (var space in localState.Spaces)
        {
            spaceVersions[space.Id] = space.UpdatedAt;
            if (!incremental || !_sentSpaces.TryGetValue(space.Id, out long sent) || sent != space.UpdatedAt)
            {
                statements.Add((
                    """
                    INSERT INTO spaces (id, name, icon, sort_order, is_isolated, updated_at, deleted_at)
                    VALUES (?, ?, ?, ?, ?, ?, NULL)
                    ON CONFLICT(id) DO UPDATE SET
                        name = excluded.name,
                        icon = excluded.icon,
                        sort_order = excluded.sort_order,
                        is_isolated = excluded.is_isolated,
                        updated_at = excluded.updated_at,
                        deleted_at = NULL
                    WHERE excluded.updated_at > spaces.updated_at AND spaces.deleted_at IS NULL;
                    """,
                    new object?[]
                    {
                        space.Id,
                        space.Name,
                        space.Icon,
                        space.SortOrder,
                        space.IsIsolated ? 1 : 0,
                        space.UpdatedAt
                    }));
            }

            // 2. Push PinnedTabs y Tabs con URL válida
            foreach (var tab in space.PinnedTabs.Concat(space.Tabs))
            {
                if (tab.IsNewTabPage || string.IsNullOrWhiteSpace(tab.Url))
                    continue;

                tabVersions[tab.Id] = tab.UpdatedAt;
                if (incremental && _sentTabs.TryGetValue(tab.Id, out long previous) && previous == tab.UpdatedAt)
                    continue;

                statements.Add((
                    """
                    INSERT INTO tabs (id, space_id, device_id, url, title, favicon_url, is_pinned, sort_order, updated_at, deleted_at)
                    VALUES (?, ?, ?, ?, ?, NULL, ?, ?, ?, NULL)
                    ON CONFLICT(id) DO UPDATE SET
                        space_id = excluded.space_id,
                        device_id = excluded.device_id,
                        url = excluded.url,
                        title = excluded.title,
                        is_pinned = excluded.is_pinned,
                        sort_order = excluded.sort_order,
                        updated_at = excluded.updated_at,
                        deleted_at = NULL
                    WHERE excluded.updated_at > tabs.updated_at AND tabs.deleted_at IS NULL;
                    """,
                    new object?[]
                    {
                        tab.Id,
                        space.Id,
                        config.DeviceId,
                        tab.Url,
                        tab.Title,
                        tab.IsPinned ? 1 : 0,
                        tab.SortOrder,
                        tab.UpdatedAt
                    }));
            }
        }

        // 3. Push soft-deletes (tombstones)
        foreach (var delTab in localState.DeletedTabs)
        {
            statements.Add((
                "UPDATE tabs SET deleted_at = ?, updated_at = ? WHERE id = ? AND updated_at <= ?;",
                new object?[] { delTab.DeletedAt, delTab.DeletedAt, delTab.Id, delTab.DeletedAt }));
        }

        foreach (var delSpace in localState.DeletedSpaces)
        {
            statements.Add((
                "UPDATE spaces SET deleted_at = ?, updated_at = ? WHERE id = ? AND updated_at <= ?;",
                new object?[] { delSpace.DeletedAt, delSpace.DeletedAt, delSpace.Id, delSpace.DeletedAt }));
        }

        // Comparar versiones por ID evita depender del reloj de cada dispositivo.
        var knownTabs = new Dictionary<string, long>();
        if (incremental && displayedTabs != null)
            foreach (var tab in displayedTabs) knownTabs[tab.Id] = tab.UpdatedAt;
        foreach (var pair in tabVersions) knownTabs[pair.Key] = pair.Value;
        foreach (var deleted in localState.DeletedTabs) knownTabs.Remove(deleted.Id);

        string spacesJson = JsonSerializer.Serialize(spaceVersions);
        string tabsJson = JsonSerializer.Serialize(knownTabs);
        int pullSpacesIndex = statements.Count;
        statements.Add((
            """
            SELECT id, name, icon, sort_order, is_isolated, updated_at FROM spaces
            WHERE deleted_at IS NULL AND (id, updated_at) NOT IN (SELECT key, value FROM json_each(?))
            ORDER BY sort_order ASC;
            """, new object?[] { spacesJson }));

        int pullTabsIndex = statements.Count;
        statements.Add((
            """
            SELECT id, space_id, device_id, url, title, is_pinned, sort_order, updated_at FROM tabs
            WHERE deleted_at IS NULL AND space_id IN (SELECT id FROM spaces WHERE deleted_at IS NULL)
              AND (id, updated_at) NOT IN (SELECT key, value FROM json_each(?))
            ORDER BY sort_order ASC;
            """, new object?[] { tabsJson }));

        int deletedIndex = statements.Count;
        statements.Add(("SELECT id, deleted_at FROM spaces WHERE deleted_at IS NOT NULL AND id IN (SELECT key FROM json_each(?));",
            new object?[] { spacesJson }));
        statements.Add(("SELECT id, deleted_at FROM tabs WHERE deleted_at IS NOT NULL AND id IN (SELECT key FROM json_each(?));",
            new object?[] { tabsJson }));

        var (ok, doc, error) = await ExecutePipelineAsync(pipelineUrl, authToken, statements, ct);
        if (!ok || doc == null)
        {
            return new SyncResult { Success = false, Message = error ?? "Error de sincronización con Turso." };
        }

        using var responseDocument = doc;
        try
        {
            var result = new SyncResult
            {
                Success = true,
                IsIncremental = incremental,
                Message = "Sincronizado",
                SyncedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            var results = responseDocument.RootElement.GetProperty("results");
            if (!TryGetRows(results, pullSpacesIndex, out _) || !TryGetRows(results, pullTabsIndex, out _) ||
                !TryGetRows(results, deletedIndex, out var spaces) || !TryGetRows(results, deletedIndex + 1, out var tabs))
                return new SyncResult { Message = "Respuesta de sincronización incompleta." };

            ParseSpacesResult(results, pullSpacesIndex, result.RemoteSpaces);
            ParseTabsResult(results, pullTabsIndex, config.DeviceId, result);
            foreach (var row in spaces.EnumerateArray())
                result.DeletedSpaces.Add(ReadCellString(row[0]));
            foreach (var row in tabs.EnumerateArray())
                result.DeletedTabs.Add(ReadCellString(row[0]));

            _lastEndpoint = pipelineUrl;
            _sentTabs = tabVersions;
            _sentSpaces = spaceVersions;
            return result;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IndexOutOfRangeException)
        {
            return new SyncResult { Message = "Datos de sincronización inválidos." };
        }
    }

    private async Task<(bool Ok, JsonDocument? Document, string? Error)> ExecutePipelineAsync(
        string pipelineUrl,
        string authToken,
        IReadOnlyList<(string Sql, object?[] Args)> statements,
        CancellationToken ct)
    {
        try
        {
            string payload = BuildPipelineJson(statements);
            using var request = new HttpRequestMessage(HttpMethod.Post, pipelineUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken);
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, ct);
            string body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                return (false, null, $"HTTP {(int)response.StatusCode}: {Truncate(body, 140)}");
            }

            var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("results", out var resultsEl) &&
                resultsEl.ValueKind == JsonValueKind.Array && resultsEl.GetArrayLength() == statements.Count + 1)
            {
                foreach (var item in resultsEl.EnumerateArray())
                {
                    if (!item.TryGetProperty("type", out var typeProp) || typeProp.GetString() != "ok")
                    {
                        string msg = item.TryGetProperty("error", out var errObj) &&
                                     errObj.TryGetProperty("message", out var msgProp)
                            ? (msgProp.GetString() ?? "Error SQL en Turso")
                            : "Error SQL en Turso";
                        doc.Dispose();
                        return (false, null, msg);
                    }
                }
            }

            else
            {
                doc.Dispose();
                return (false, null, "Respuesta incompleta de Turso.");
            }
            return (true, doc, null);
        }
        catch (TaskCanceledException)
        {
            return (false, null, "Tiempo de espera agotado al conectar con Turso.");
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }

    private static string BuildPipelineJson(IReadOnlyList<(string Sql, object?[] Args)> statements)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("requests");
            writer.WriteStartArray();

            foreach (var (sql, args) in statements)
            {
                writer.WriteStartObject();
                writer.WriteString("type", "execute");
                writer.WritePropertyName("stmt");
                writer.WriteStartObject();
                writer.WriteString("sql", sql);

                if (args.Length > 0)
                {
                    writer.WritePropertyName("args");
                    writer.WriteStartArray();
                    foreach (var arg in args)
                    {
                        writer.WriteStartObject();
                        switch (arg)
                        {
                            case null:
                                writer.WriteString("type", "null");
                                break;
                            case int i:
                                writer.WriteString("type", "integer");
                                writer.WriteString("value", i.ToString());
                                break;
                            case long l:
                                writer.WriteString("type", "integer");
                                writer.WriteString("value", l.ToString());
                                break;
                            default:
                                writer.WriteString("type", "text");
                                writer.WriteString("value", arg.ToString() ?? string.Empty);
                                break;
                        }
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteStartObject();
            writer.WriteString("type", "close");
            writer.WriteEndObject();

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void ParseSpacesResult(JsonElement resultsArray, int index, List<LocalSpaceState> target)
    {
        if (!TryGetRows(resultsArray, index, out var rows)) return;

        foreach (var row in rows.EnumerateArray())
        {
            if (row.GetArrayLength() < 6 || !LocalStateService.IsSafeSpaceId(ReadCellString(row[0])))
                throw new JsonException("Espacio remoto inválido.");
            target.Add(new LocalSpaceState
            {
                Id = ReadCellString(row[0]),
                Name = ReadCellString(row[1]),
                Icon = ReadCellString(row[2]),
                SortOrder = (int)ReadCellLong(row[3]),
                IsIsolated = ReadCellLong(row[4]) != 0,
                UpdatedAt = ReadCellLong(row[5])
            });
        }
    }

    private static void ParseTabsResult(
        JsonElement resultsArray,
        int index,
        string localDeviceId,
        SyncResult result)
    {
        if (!TryGetRows(resultsArray, index, out var rows)) return;

        foreach (var row in rows.EnumerateArray())
        {
            if (row.GetArrayLength() < 8 || string.IsNullOrWhiteSpace(ReadCellString(row[0])))
                throw new JsonException("Pestaña remota inválida.");

            string id = ReadCellString(row[0]);
            string spaceId = ReadCellString(row[1]);
            string deviceId = ReadCellString(row[2]);
            string url = ReadCellString(row[3]);
            string title = ReadCellString(row[4]);
            bool isPinned = ReadCellLong(row[5]) != 0;
            int sortOrder = (int)ReadCellLong(row[6]);
            long updatedAt = ReadCellLong(row[7]);

            if (isPinned)
            {
                result.RemotePinnedTabs.Add(new LocalTabState
                {
                    Id = id,
                    SpaceId = spaceId,
                    Url = url,
                    Title = title,
                    IsPinned = true,
                    IsNewTabPage = false,
                    SortOrder = sortOrder,
                    UpdatedAt = updatedAt
                });
            }
            else
            {
                result.UnpinnedTabs[id] = updatedAt;
                if (deviceId == localDeviceId) continue;
                result.RemoteDeviceTabs.Add(new RemoteDeviceTab
                {
                    Id = id,
                    SpaceId = spaceId,
                    DeviceId = deviceId,
                    DeviceName = deviceId.StartsWith("android", StringComparison.OrdinalIgnoreCase) ? "Android" : deviceId,
                    Url = url,
                    Title = string.IsNullOrWhiteSpace(title) ? url : title,
                    UpdatedAt = updatedAt
                });
            }
        }
    }

    private static bool TryGetRows(JsonElement resultsArray, int index, out JsonElement rows)
    {
        rows = default;
        if (index >= resultsArray.GetArrayLength()) return false;

        var entry = resultsArray[index];
        if (!entry.TryGetProperty("response", out var resp) ||
            !resp.TryGetProperty("result", out var res) ||
            !res.TryGetProperty("rows", out rows) ||
            rows.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        return true;
    }

    private static string ReadCellString(JsonElement cell)
    {
        if (cell.ValueKind == JsonValueKind.Object && cell.TryGetProperty("value", out var val))
            return val.ValueKind == JsonValueKind.String ? (val.GetString() ?? string.Empty) : val.ToString();
        return string.Empty;
    }

    private static long ReadCellLong(JsonElement cell)
    {
        string raw = ReadCellString(cell);
        return long.TryParse(raw, out long parsed) ? parsed : throw new JsonException("Valor numérico remoto inválido.");
    }

    private static string Truncate(string s, int maxLen)
        => s.Length <= maxLen ? s : s[..maxLen] + "...";

    public void Dispose() => _httpClient.Dispose();
}
