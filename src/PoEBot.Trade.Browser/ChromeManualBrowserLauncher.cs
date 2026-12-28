using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using PoEBot.Application.Models;
using PoEBot.Application.Ports;
using PoEBot.Domain;

namespace PoEBot.Trade.Browser;

public sealed class ChromeManualBrowserLauncher : ITravelBrowserManualLauncher
{
    private readonly ChromeTravelBrowserOptions _options;
    private readonly ILogger<ChromeManualBrowserLauncher> _logger;

    public ChromeManualBrowserLauncher(
        ChromeTravelBrowserOptions options,
        ILogger<ChromeManualBrowserLauncher> logger)
    {
        _options = options;
        _logger = logger;
    }

    public Task<ManualBrowserLaunchResult> OpenWithoutDevToolsAsync(
        GameAccountId accountId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(_options.ProfileRoot))
        {
            _logger.LogWarning(
                "Manual Chrome login was not started because the browser profile root is not configured.");
            return Task.FromResult(ManualBrowserLaunchResult.ProfileRootNotConfigured);
        }

        var executablePath = ResolveExecutablePath(_options);
        if (executablePath is null)
        {
            _logger.LogWarning(
                "Manual Chrome login was not started because chrome.exe was not found.");
            return Task.FromResult(ManualBrowserLaunchResult.ChromeNotFound);
        }

        var profileDirectory = Path.Combine(_options.ProfileRoot, accountId.Value.ToString("N"));
        Directory.CreateDirectory(profileDirectory);
        var tradeUrl = new Uri(_options.SiteBaseUri, "trade/").ToString();
        var startInfo = CreateStartInfo(executablePath, profileDirectory, tradeUrl);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                _logger.LogWarning("Manual Chrome login process was not created.");
                return Task.FromResult(ManualBrowserLaunchResult.Failed);
            }

            _logger.LogInformation(
                "Opened Chrome profile without DevTools for manual login (pid {ProcessId}).",
                process.Id);
            return Task.FromResult(ManualBrowserLaunchResult.Started);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            _logger.LogWarning(
                "Manual Chrome login launch failed with {ExceptionType}: {Message}",
                exception.GetType().Name,
                exception.Message);
            return Task.FromResult(ManualBrowserLaunchResult.Failed);
        }
    }

    internal static string? ResolveExecutablePath(ChromeTravelBrowserOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ChromeExecutablePath))
        {
            var configuredPath = options.ChromeExecutablePath.Trim();
            return File.Exists(configuredPath) ? configuredPath : null;
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            var path = Path.Combine(programFiles, "Google", "Chrome", "Application", "chrome.exe");
            if (File.Exists(path))
            {
                return path;
            }
        }

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            var path = Path.Combine(programFilesX86, "Google", "Chrome", "Application", "chrome.exe");
            if (File.Exists(path))
            {
                return path;
            }
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var path = Path.Combine(localAppData, "Google", "Chrome", "Application", "chrome.exe");
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    internal static ProcessStartInfo CreateStartInfo(
        string executablePath,
        string profileDirectory,
        string tradeUrl)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            WorkingDirectory = profileDirectory,
        };
        startInfo.ArgumentList.Add($"--user-data-dir={profileDirectory}");
        startInfo.ArgumentList.Add("--no-first-run");
        startInfo.ArgumentList.Add("--no-default-browser-check");
        startInfo.ArgumentList.Add(tradeUrl);
        return startInfo;
    }
}
