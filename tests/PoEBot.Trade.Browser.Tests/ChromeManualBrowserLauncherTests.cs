using PoEBot.Trade.Browser;

namespace PoEBot.Trade.Browser.Tests;

public sealed class ChromeManualBrowserLauncherTests
{
    [Fact]
    public void CreateStartInfo_Uses_Managed_Profile_Without_DevTools_Or_Automation_Flags()
    {
        var startInfo = ChromeManualBrowserLauncher.CreateStartInfo(
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\poebota-data\chrome-profiles\00000000000000000000000000000002",
            "https://pathofexile2.com/trade/");

        Assert.False(startInfo.UseShellExecute);
        Assert.Equal(@"C:\poebota-data\chrome-profiles\00000000000000000000000000000002", startInfo.WorkingDirectory);
        Assert.Contains(
            "--user-data-dir=C:\\poebota-data\\chrome-profiles\\00000000000000000000000000000002",
            startInfo.ArgumentList);
        Assert.Contains("--no-first-run", startInfo.ArgumentList);
        Assert.Contains("--no-default-browser-check", startInfo.ArgumentList);
        Assert.Contains("https://pathofexile2.com/trade/", startInfo.ArgumentList);
        Assert.DoesNotContain(
            startInfo.ArgumentList,
            argument => argument.StartsWith("--remote-debugging", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            startInfo.ArgumentList,
            argument => argument.StartsWith("--enable-automation", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            startInfo.ArgumentList,
            argument => argument.StartsWith("--disable-extensions", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            startInfo.ArgumentList,
            argument => argument.StartsWith("--no-sandbox", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ResolveExecutablePath_Uses_Configured_Path_When_File_Exists()
    {
        var configuredPath = typeof(ChromeManualBrowserLauncherTests).Assembly.Location;
        var options = new ChromeTravelBrowserOptions
        {
            ChromeExecutablePath = configuredPath,
        };

        Assert.Equal(configuredPath, ChromeManualBrowserLauncher.ResolveExecutablePath(options));
    }
}
