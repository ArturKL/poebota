using PoEBot.Trade.Browser;

namespace PoEBot.Trade.Browser.Tests;

public sealed class BrowserOptionsTests
{
    [Fact]
    public void Defaults_Target_New_Domain_And_Local_Profile_Root_Is_Explicitly_Configurable()
    {
        var options = new ChromeTravelBrowserOptions();

        Assert.Equal("https://pathofexile2.com/", options.SiteBaseUri.ToString());
        Assert.Equal(string.Empty, options.ProfileRoot);
        Assert.InRange(options.RequestTimeoutSeconds, 1, 60);
        Assert.InRange(options.NavigationTimeoutSeconds, 1, 120);
    }
}
