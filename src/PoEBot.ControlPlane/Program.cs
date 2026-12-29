using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Ports;
using PoEBot.Application.Services;
using PoEBot.ControlPlane.Components;
using PoEBot.ControlPlane.Services;
using PoEBot.Game.Windows;
using PoEBot.Infrastructure.Persistence;
using PoEBot.Trade.Browser;
using PoEBot.Trade.Http;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options =>
{
    options.SingleLine = false;
    options.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
});

var port = builder.Configuration.GetValue<int?>("ControlPlane:Port") ?? 5180;
if (port is < 1 or > 65535)
{
    throw new InvalidOperationException("ControlPlane:Port must be between 1 and 65535.");
}

builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));

var configuredDataDirectory = builder.Configuration["Storage:DataDirectory"];
var dataDirectory = string.IsNullOrWhiteSpace(configuredDataDirectory)
    ? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "poebota")
    : Path.GetFullPath(configuredDataDirectory, builder.Environment.ContentRootPath);
Directory.CreateDirectory(dataDirectory);
var playwrightTempDirectory = Path.Combine(dataDirectory, "tmp");
Directory.CreateDirectory(playwrightTempDirectory);
Environment.SetEnvironmentVariable("TEMP", playwrightTempDirectory);
Environment.SetEnvironmentVariable("TMP", playwrightTempDirectory);
Environment.SetEnvironmentVariable("TMPDIR", playwrightTempDirectory);
var databasePath = Path.Combine(dataDirectory, "poebota.db");
var connectionString = new SqliteConnectionStringBuilder
{
    DataSource = databasePath,
    ForeignKeys = true,
    DefaultTimeout = 5,
}.ToString();

var tradeOptions = builder.Configuration.GetSection("TradeHttp").Get<TradeHttpOptions>()
    ?? new TradeHttpOptions();
if (tradeOptions.Sources.Count == 0)
{
    throw new InvalidOperationException("TradeHttp:Sources must contain at least one trade site.");
}

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(tradeOptions);
builder.Services.AddDbContextFactory<PoEBotDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddScoped<ISearchProfileRepository, SqliteSearchProfileRepository>();
builder.Services.AddScoped<IPollingStore, SqlitePollingStore>();
builder.Services.AddScoped<IFeedQueryRepository, SqliteFeedQueryRepository>();
builder.Services.AddScoped<ILotJourneyQueryRepository, SqliteLotJourneyQueryRepository>();
builder.Services.AddSingleton<TradeRateLimiter>();
builder.Services.AddSingleton<ITradeLinkImporter, TradeLinkImporter>();
builder.Services.AddHttpClient<ITradeReadClient, HttpTradeReadClient>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(tradeOptions.RequestTimeoutSeconds, 1, 300));
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
    });
builder.Services.AddScoped<SearchProfileService>();
builder.Services.AddScoped<FeedQueryService>();
builder.Services.AddScoped<LotJourneyQueryService>();
builder.Services.AddScoped<PollingCoordinator>();
builder.Services.AddSingleton<PollingWorker>();
builder.Services.AddHostedService(services => services.GetRequiredService<PollingWorker>());

var browserOptions = builder.Configuration.GetSection("Travel:Browser").Get<ChromeTravelBrowserOptions>()
    ?? new ChromeTravelBrowserOptions();
if (string.IsNullOrWhiteSpace(browserOptions.ProfileRoot))
{
    browserOptions.ProfileRoot = Path.Combine(dataDirectory, "chrome-profiles");
}

var gameOptions = builder.Configuration.GetSection("Travel:Game").Get<WindowsGameOptions>()
    ?? new WindowsGameOptions();
if (string.IsNullOrWhiteSpace(gameOptions.DiagnosticsDirectory))
{
    gameOptions.DiagnosticsDirectory = Path.Combine(dataDirectory, "travel-diagnostics");
}

var travelOptions = builder.Configuration.GetSection("Travel:Execution").Get<TravelExecutionOptions>()
    ?? new TravelExecutionOptions();
builder.Services.AddSingleton(browserOptions);
builder.Services.AddSingleton(gameOptions);
builder.Services.AddSingleton(travelOptions);
builder.Services.AddSingleton<ChromeTravelBrowser>();
builder.Services.AddSingleton<ITravelBrowserSession>(services => services.GetRequiredService<ChromeTravelBrowser>());
builder.Services.AddSingleton<ITravelRequestExecutor>(services => services.GetRequiredService<ChromeTravelBrowser>());
builder.Services.AddSingleton<ITravelBrowserManualLauncher, ChromeManualBrowserLauncher>();
builder.Services.AddSingleton<ITradeLiveClient, ChromeLiveTradeClient>();
builder.Services.AddSingleton<IGameScreenReader, WindowsGameScreenReader>();
builder.Services.AddScoped<ITravelActionStore, SqliteTravelActionStore>();
builder.Services.AddScoped<TravelActionService>();
builder.Services.AddScoped<TravelActionProcessor>();
builder.Services.AddSingleton<TravelWorker>();
builder.Services.AddHostedService(services => services.GetRequiredService<TravelWorker>());
builder.Services.AddSingleton<LiveSearchWorker>();
builder.Services.AddHostedService(services => services.GetRequiredService<LiveSearchWorker>());

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var contextFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<PoEBotDbContext>>();
    await DatabaseInitializer.MigrateAsync(contextFactory);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
