using System.IO;
using SearchWin.Services;

namespace SearchWin.Tests;

public class BrowserServicesTests
{
    [Theory]
    [InlineData("example.org/path", "Brave", "https://example.org/path")]
    [InlineData(" dos palabras ", "Google", "https://www.google.com/search?q=dos%20palabras")]
    [InlineData("c++", "DuckDuckGo", "https://duckduckgo.com/?q=c%2B%2B")]
    [InlineData("https://example.org/p?utm_source=mail&k=1#x", "Google", "https://example.org/p?k=1#x")]
    public void ResolvesAddressesAndSearches(string input, string engine, string expected)
        => Assert.Equal(expected, NavigationService.Resolve(input, engine));

    [Theory]
    [InlineData("#banner > div:nth-of-type(1)", true)]
    [InlineData("div.card", true)]
    [InlineData("body {display:none}", false)]
    [InlineData("*", false)]
    public void ValidatesSelectors(string selector, bool expected)
        => Assert.Equal(expected, PageScripts.IsSafeSelector(selector));

    [Fact]
    public void BlocksTrackingSubdomainsButAllowsNormalBingNavigation()
    {
        var blocker = new AdBlockService();
        Assert.True(blocker.ShouldBlock(new Uri("https://ads.doubleclick.net/")));
        Assert.False(blocker.ShouldBlock(new Uri("https://www.bing.com/")));
        blocker.IsEnabled = false;
        Assert.False(blocker.ShouldBlock(new Uri("https://doubleclick.net/")));
    }

    [Fact]
    public void RejectsOversizedPngBeforeDecoding()
    {
        using var stream = new MemoryStream();
        stream.Write(Convert.FromHexString("89504E470D0A1A0A0000000D494844520000040100000020"));
        stream.SetLength(33);
        Assert.Null(FaviconService.DecodeFavicon(stream));
    }
}
