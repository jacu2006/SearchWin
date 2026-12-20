using System.IO;
using System.Text.Json;
using SearchWin.Models;
using SearchWin.Services;

namespace SearchWin.Tests;

public sealed class LocalStateTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("SearchWinTests-");
    private readonly LocalStateService _storage;
    private string StatePath => Path.Combine(_folder.FullName, "state.json");

    public LocalStateTests() => _storage = new LocalStateService(_folder.FullName);

    private static LocalAppState State(string name) => new()
    {
        Spaces = { new LocalSpaceState { Id = "general", Name = name } }
    };

    [Fact]
    public async Task MigratesPlainJsonAndProtectsBothCopies()
    {
        File.WriteAllText(StatePath, JsonSerializer.Serialize(State("previous-session")));
        Assert.Equal("previous-session", _storage.LoadAppState()?.Spaces[0].Name);
        Assert.True(await _storage.SaveAppStateAsync(State("current-session")));
        Assert.DoesNotContain("current-session", File.ReadAllText(StatePath));
        Assert.DoesNotContain("previous-session", File.ReadAllText(StatePath + ".bak"));
        Assert.Equal("current-session", _storage.LoadAppState()?.Spaces[0].Name);
        File.WriteAllText(StatePath, "{");
        Assert.Equal("previous-session", _storage.LoadAppState()?.Spaces[0].Name);
        Assert.True(await _storage.SaveAppStateAsync(State("restored")));
        Assert.Single(_folder.GetFiles("*.recovery"));
        Assert.Empty(_folder.GetFiles("*.tmp"));
    }

    [Fact]
    public async Task QueuedWritesKeepTheLastSnapshot()
    {
        var writes = Enumerable.Range(1, 20).Select(i => _storage.SaveAppStateAsync(State($"space-{i}"))).ToList();
        Assert.All(await Task.WhenAll(writes), success => Assert.True(success));
        Assert.Equal("space-20", _storage.LoadAppState()?.Spaces[0].Name);
    }

    [Fact]
    public void DownloadNamePreservesExistingFiles()
    {
        File.WriteAllText(Path.Combine(_folder.FullName, "report.pdf"), "original");
        var target = DownloadService.EnsureUniqueFilePath(_folder.FullName, "report.pdf");
        Assert.Equal("report (1).pdf", Path.GetFileName(target));
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
