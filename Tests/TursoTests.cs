using System.Net;
using System.Net.Http;
using System.Text.Json;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin.Tests;

public class TursoTests
{
    private readonly SyncConfig _config = new() { DatabaseUrl = "libsql://test.invalid", DeviceId = "local" };

    [Theory]
    [InlineData("http://test.invalid")]
    [InlineData("https://user:password@test.invalid")]
    [InlineData("https://test.invalid/?token=secret")]
    public async Task RejectsUnsafeEndpointBeforeSendingCredentials(string url)
    {
        var handler = new PipelineHandler();
        using var service = new TursoSyncService(handler);
        _config.DatabaseUrl = url;
        var result = await service.SyncAsync(_config, "dummy", new LocalAppState());
        Assert.False(result.Success);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task IncrementalUploadRetriesUnconfirmedVersions()
    {
        var handler = new PipelineHandler();
        using var service = new TursoSyncService(handler);
        var tab = new LocalTabState { Id = "a", Url = "https://example.org", UpdatedAt = 1 };
        var state = new LocalAppState { Spaces = { new LocalSpaceState { Id = "work", Tabs = { tab } } } };
        async Task<SyncResult> Sync() => await service.SyncAsync(_config, "dummy", state);

        Assert.True((await Sync()).Success);
        Assert.Equal(2, handler.Upserts);
        Assert.True((await Sync()).IsIncremental);
        Assert.Equal(0, handler.Upserts);
        tab.UpdatedAt++;
        handler.Incomplete = true;
        Assert.False((await Sync()).Success);
        handler.Incomplete = false;
        Assert.True((await Sync()).Success);
        Assert.Equal(1, handler.Upserts);
        _config.DatabaseUrl = "https://other.invalid";
        Assert.False((await Sync()).IsIncremental);
        Assert.Equal(2, handler.Upserts);
    }

    [Fact]
    public void AcknowledgementRetainsConcurrentClosuresAndConflicts()
    {
        var sent = new LocalAppState
        {
            DeletedTabs = { new() { Id = "confirmed" }, new() { Id = "conflict" } }
        };
        var pending = sent.DeletedTabs.ToList();
        pending.Add(new DeletedEntityRecord { Id = "during" });
        var result = new SyncResult { UnpinnedTabs = { ["conflict"] = 2 } };
        result.AcknowledgeDeletes(sent, new(), pending);
        Assert.Equal(3, pending.Count);
        result.Success = true;
        result.AcknowledgeDeletes(sent, new(), pending);
        Assert.True(result.HasDeleteConflicts);
        Assert.Equal(new[] { "conflict", "during" }, pending.Select(d => d.Id));
    }

    private sealed class PipelineHandler : HttpMessageHandler
    {
        internal int Calls { get; private set; }
        internal int Upserts { get; private set; }
        internal bool Incomplete { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Upserts = 0;
            using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var results = new List<object>();
            foreach (var item in document.RootElement.GetProperty("requests").EnumerateArray())
            {
                if (item.TryGetProperty("stmt", out var statement) &&
                    statement.GetProperty("sql").GetString()!.StartsWith("INSERT", StringComparison.Ordinal))
                    Upserts++;
                results.Add(new { type = "ok", response = new { result = new { rows = Array.Empty<object>() } } });
            }
            if (Incomplete) results.RemoveAt(results.Count - 1);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { results }))
            };
        }
    }
}
