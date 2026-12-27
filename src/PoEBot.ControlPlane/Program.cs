using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PoEBot.Application.Ports;
using PoEBot.Application.Services;
using PoEBot.ControlPlane.Components;
using PoEBot.ControlPlane.Services;
using PoEBot.Infrastructure.Persistence;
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
builder.Services.AddScoped<PollingCoordinator>();
builder.Services.AddSingleton<PollingWorker>();
builder.Services.AddHostedService(services => services.GetRequiredService<PollingWorker>());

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
