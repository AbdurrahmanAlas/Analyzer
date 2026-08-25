using Analyzer.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Analyzer.Application;
using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Application.Services;
using Analyzer.Domain.Enums;
using Analyzer.Infrastructure.MarketData;
using Analyzer.Infrastructure.News;
using Analyzer.Infrastructure.Repositories;
using Analyzer.Infrastructure.Services;
using Analyzer.Jobs;
using Analyzer.Services;
using Hangfire;
using System.Diagnostics;

var sourceWebRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "wwwroot"));
var builder = Directory.Exists(sourceWebRoot)
    ? WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = args,
        WebRootPath = sourceWebRoot
    })
    : WebApplication.CreateBuilder(args);

// Masaüstü çalıştırmada Windows Event Log yazma izni olmayabilir. Bir ağ hatası
// yüzünden logger'ın kendisinin uygulamayı düşürmemesi için güvenli sağlayıcılar.
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

static Dictionary<string, string?> CreatePortableFallbackConfiguration() => new()
{
    ["ConnectionStrings:DefaultConnection"] = "Data Source=AnalyzerPortable.db",
    ["Database:Provider"] = "Sqlite",
    ["Database:MigrateOnStartup"] = "true",
    ["MarketData:Provider"] = "IsYatirim",
    ["MarketData:YahooFinanceBaseUrl"] = "https://query1.finance.yahoo.com/",
    ["MarketData:IsYatirimBaseUrl"] = "https://www.isyatirim.com.tr/",
    ["LocalApp:UseFixedUrl"] = "true",
        ["LocalApp:OpenBrowserOnStart"] = "true",
        ["LocalApp:Url"] = "http://127.0.0.1:8788",
        ["LiveRefresh:Enabled"] = "true",
        ["LiveRefresh:IntervalSeconds"] = "45",
        ["LiveRefresh:CacheSeconds"] = "15",
        ["Hangfire:EnableServer"] = "false",
    ["Hangfire:EnableDashboard"] = "false",
    ["Hangfire:DashboardPath"] = "/jobs",
    ["Hangfire:DailySyncCron"] = "0 19 * * 1-5",
    ["Hangfire:SyncTradingDays"] = "260",
    ["ParticipationCompliance:SourceName"] = "BIST Katılım Tüm (XKTUM)",
    ["ParticipationCompliance:SourceDate"] = "2026-05-01",
    ["ParticipationCompliance:Profiles:CCOLA:Note"] =
        "Coca-Cola İçecek; BIST Katılım Tüm endeksinde yer almıyor — katılım uygun değil."
};

static bool CanConnectToDatabase(string connectionString, bool useSqlite)
{
    try
    {
        var optionsBuilder = new DbContextOptionsBuilder<AnalyzerDbContext>();

        if (useSqlite)
        {
            optionsBuilder.UseSqlite(connectionString);
        }
        else
        {
            optionsBuilder.UseSqlServer(connectionString, sql =>
            {
                sql.CommandTimeout(3);
            });
        }

        using var dbContext = new AnalyzerDbContext(optionsBuilder.Options);

        if (useSqlite)
        {
            return dbContext.Database.CanConnect();
        }

        // SQL Server acilista uzun beklemeyi onle: kisa timeout.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        return dbContext.Database.CanConnectAsync(cts.Token).GetAwaiter().GetResult();
    }
    catch
    {
        return false;
    }
}

if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("DefaultConnection")))
{
    builder.Configuration.AddInMemoryCollection(CreatePortableFallbackConfiguration());
}

var databaseProvider = builder.Configuration["Database:Provider"] ?? "SqlServer";
var useSqlite = string.Equals(databaseProvider, "Sqlite", StringComparison.OrdinalIgnoreCase);
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

if (!string.IsNullOrWhiteSpace(connectionString) && !CanConnectToDatabase(connectionString, useSqlite))
{
    builder.Configuration.AddInMemoryCollection(CreatePortableFallbackConfiguration());
    databaseProvider = builder.Configuration["Database:Provider"] ?? "Sqlite";
    useSqlite = true;
    connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
}

var localAppUrl = builder.Configuration["LocalApp:Url"] ?? "http://127.0.0.1:8788";
var isAzureAppService = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"));
var enableHangfireServer = builder.Configuration.GetValue("Hangfire:EnableServer", false);
var enableHangfireDashboard = builder.Configuration.GetValue("Hangfire:EnableDashboard", false);
var enableHangfire = !useSqlite && (enableHangfireServer || enableHangfireDashboard);
var hasExternalUrlConfiguration =
    !string.IsNullOrWhiteSpace(builder.Configuration["ASPNETCORE_URLS"]) ||
    !string.IsNullOrWhiteSpace(builder.Configuration["urls"]);

if (builder.Configuration.GetValue("LocalApp:UseFixedUrl", false) &&
    !isAzureAppService &&
    !hasExternalUrlConfiguration)
{
    builder.WebHost.UseUrls(localAppUrl);
}

// Razor Pages
builder.Services.AddMemoryCache();
builder.Services.AddRazorPages();
builder.Services.AddScoped<IStockRepository, StockRepository>();
var marketDataProvider = builder.Configuration["MarketData:Provider"];

if (string.Equals(marketDataProvider, "Mock", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddScoped<IMarketDataProvider, MockBistMarketDataProvider>();
}
else if (string.Equals(marketDataProvider, "Yahoo", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddHttpClient<YahooFinanceMarketDataProvider>(client =>
    {
        var baseUrl = builder.Configuration["MarketData:YahooFinanceBaseUrl"] ??
            "https://query1.finance.yahoo.com/";

        client.BaseAddress = new Uri(baseUrl);
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
    });

    builder.Services.AddScoped<IMarketDataProvider>(sp =>
        new CachingMarketDataProvider(
            sp.GetRequiredService<YahooFinanceMarketDataProvider>(),
            sp.GetRequiredService<IMemoryCache>(),
            TimeSpan.FromMinutes(10)));
}
else
{
    builder.Services.AddHttpClient<IsYatirimMarketDataProvider>(client =>
    {
        var baseUrl = builder.Configuration["MarketData:IsYatirimBaseUrl"] ??
            "https://www.isyatirim.com.tr/";

        client.BaseAddress = new Uri(baseUrl);
        client.Timeout = TimeSpan.FromSeconds(6);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
    });

    builder.Services.AddHttpClient<YahooFinanceMarketDataProvider>(client =>
    {
        var baseUrl = builder.Configuration["MarketData:YahooFinanceBaseUrl"] ??
            "https://query1.finance.yahoo.com/";

        client.BaseAddress = new Uri(baseUrl);
        client.Timeout = TimeSpan.FromSeconds(8);
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
    });

    builder.Services.AddScoped<CompositeMarketDataProvider>();
    builder.Services.AddScoped<IMarketDataProvider>(sp =>
        new CachingMarketDataProvider(
            sp.GetRequiredService<CompositeMarketDataProvider>(),
            sp.GetRequiredService<IMemoryCache>(),
            TimeSpan.FromMinutes(10)));
}

builder.Services.AddScoped<IStockAnalysisService, StockAnalysisService>();
builder.Services.AddHttpClient<IMacroNewsImpactService, GoogleNewsRssMacroNewsService>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(3);
    client.DefaultRequestHeaders.TryAddWithoutValidation(
        "User-Agent",
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
});
builder.Services.AddScoped<IDashboardLiveService, DashboardLiveService>();
builder.Services.AddScoped<IInstantQuoteService, InstantQuoteService>();
builder.Services.AddHostedService<DashboardWarmupHostedService>();
builder.Services.AddScoped<IIntradaySignalTracker, IntradaySignalTracker>();
builder.Services.AddScoped<IBacktestService, BacktestService>();
builder.Services.AddScoped<IMarketDataSyncService, MarketDataSyncService>();
builder.Services.AddScoped<IStockDetailService, StockDetailService>();
builder.Services.AddScoped<IParticipationComplianceProvider, ConfiguredParticipationComplianceProvider>();
builder.Services.AddScoped<IAnalysisPersistenceService, AnalysisPersistenceService>();
builder.Services.AddScoped<DailyMarketDataSyncJob>();
// DbContext
builder.Services.AddDbContext<AnalyzerDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ??
        throw new InvalidOperationException("DefaultConnection connection string is missing.");

    if (useSqlite)
    {
        options.UseSqlite(connectionString);
    }
    else
    {
        options.UseSqlServer(connectionString);
    }
});

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("DefaultConnection connection string is missing.");
}

if (enableHangfire)
{
    builder.Services.AddHangfire(configuration =>
    {
        configuration
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseSqlServerStorage(connectionString);
    });
}

if (enableHangfire && enableHangfireServer)
{
    builder.Services.AddHangfireServer();
}

var app = builder.Build();

// Global yakalanmayan hatalar uygulamayi sessizce dusurmesin.
AppDomain.CurrentDomain.UnhandledException += (_, args) =>
{
    if (args.ExceptionObject is Exception exception)
    {
        app.Logger.LogCritical(exception, "Yakalanmayan uygulama hatasi.");
    }
};

TaskScheduler.UnobservedTaskException += (_, args) =>
{
    app.Logger.LogError(args.Exception, "Gozlemlenmeyen arka plan task hatasi.");
    args.SetObserved();
};

try
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<AnalyzerDbContext>();

    if (useSqlite)
    {
        dbContext.Database.EnsureCreated();
        EnsureIntradaySqliteSchema(dbContext);
    }
    else
    {
        EnsureIntradaySqlServerSchema(dbContext);

        if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
        {
            dbContext.Database.Migrate();
        }
    }
}
catch (Exception exception)
{
    app.Logger.LogError(exception, "Veritabani baslatma hatasi. Uygulama sinirli modda devam edecek.");
}

// Configure the HTTP request pipeline.
app.UseExceptionHandler("/Error");

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

// Yerel HTTP (8788) kullanirken HTTPS yonlendirme port yoksa uyari uretir / sorun cikarabilir.
var urlsForHttpsCheck =
    builder.Configuration["ASPNETCORE_URLS"] ??
    builder.Configuration["urls"] ??
    localAppUrl;
if (urlsForHttpsCheck.Contains("https://", StringComparison.OrdinalIgnoreCase))
{
    app.UseHttpsRedirection();
}

app.UseStaticFiles();

app.UseRouting();

app.UseAuthorization();

var dashboardPath = app.Configuration["Hangfire:DashboardPath"] ?? "/jobs";
if (enableHangfire && enableHangfireDashboard)
{
    app.UseHangfireDashboard(dashboardPath);
}

app.MapRazorPages();
app.MapGet("/Katilim", context =>
{
    context.Response.Redirect("/Participation");
    return Task.CompletedTask;
});
app.MapGet("/katilim-endeksi", context =>
{
    context.Response.Redirect("/Participation");
    return Task.CompletedTask;
});

app.MapGet("/api/dashboard/macro-news", async (
    IMacroNewsImpactService macroNewsImpactService,
    ILoggerFactory loggerFactory,
    DateTime? asOf,
    CancellationToken cancellationToken) =>
{
    try
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        var news = await macroNewsImpactService.GetImpactAsync(cts.Token, asOf);
        return Results.Json(news);
    }
    catch (OperationCanceledException)
    {
        return Results.Json(new MacroNewsImpact
        {
            Stance = "Neutral",
            StanceLabel = "Zaman aşımı",
            StanceBadge = "bg-warning text-dark",
            Summary = "Haber taraması zaman aşımına uğradı. Tekrar deneyin.",
            FetchedAt = DateTime.Now,
            AsOfDateText = (asOf ?? DateTime.Today).ToString("dd.MM.yyyy")
        });
    }
    catch (Exception exception)
    {
        loggerFactory.CreateLogger("MacroNewsApi").LogWarning(exception, "Makro haber API hatasi.");
        return Results.Json(new MacroNewsImpact
        {
            Stance = "Neutral",
            StanceLabel = "Hata",
            StanceBadge = "bg-danger",
            Summary = "Haberler alınamadı (ağ). Biraz sonra tekrar deneyin.",
            FetchedAt = DateTime.Now
        });
    }
});

app.MapGet("/api/dashboard/instant-quote", async (
    string symbol,
    IInstantQuoteService quoteService,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(symbol))
    {
        return Results.BadRequest();
    }

    var quote = await quoteService.GetLiveQuoteAsync(symbol, cancellationToken);
    return quote is null ? Results.NotFound() : Results.Json(quote);
});

app.MapGet("/api/dashboard/instant-buy", async (
    IDashboardLiveService liveService,
    ILoggerFactory loggerFactory,
    DateTime? asOf,
    bool? fresh,
    CancellationToken cancellationToken) =>
{
    try
    {
        var controlOpts = BistMarketHours.GetControlDateOptions();
        var session = controlOpts.First(o => o.Kind == "today").Date;
        var selected = asOf?.Date ?? session;
        var kind = controlOpts.FirstOrDefault(o => o.Date == selected)?.Kind
            ?? (selected < session ? "past" : selected > session ? "forward" : "today");

        var (dashboard, fromCache, isPending) = await liveService.GetDashboardAsync(
            cancellationToken,
            includeAllStocks: false,
            asOfDate: selected,
            forceRefresh: fresh == true);

        var response = InstantBuyMapper.Map(
            dashboard,
            fromCache,
            isPending,
            BistMarketHours.IsSessionOpen(),
            kind);

        return Results.Json(response);
    }
    catch (OperationCanceledException)
    {
        return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
    }
    catch (Exception exception)
    {
        loggerFactory.CreateLogger("InstantBuyApi").LogError(exception, "Anlik Al API hatasi.");
        return Results.Json(new InstantBuyResponse
        {
            AnalyzedAt = DateTime.Now,
            Verdict = "Bekle",
            VerdictHeadline = "BEKLE — veri alınamadı",
            VerdictDetail = "Biraz sonra tekrar deneyin."
        });
    }
});

app.MapGet("/api/dashboard/live", async (
    IDashboardLiveService liveService,
    IIntradaySignalTracker intradaySignalTracker,
    IMacroNewsImpactService macroNewsImpactService,
    ILoggerFactory loggerFactory,
    bool? onlyParticipationCompliant,
    string? recommendationFilter,
    bool? includeAllStocks,
    bool? fresh,
    DateTime? asOf,
    string? mode,
    CancellationToken cancellationToken) =>
{
    try
    {
        SignalRecommendation? filter = null;

        if (!string.IsNullOrWhiteSpace(recommendationFilter) &&
            Enum.TryParse<SignalRecommendation>(recommendationFilter, true, out var parsedFilter))
        {
            filter = parsedFilter;
        }

        var loadAll = includeAllStocks == true;
        var controlOpts = BistMarketHours.GetControlDateOptions();
        var session = controlOpts.First(o => o.Kind == "today").Date;
        var selected = asOf?.Date ?? session;
        var intradayPlanModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "premarket", "plan10", "plan11", "plan12", "plan13", "plan15", "plan17", "plan18"
        };
        var kind = !string.IsNullOrWhiteSpace(mode) && intradayPlanModes.Contains(mode)
            ? mode.ToLowerInvariant()
            : controlOpts.FirstOrDefault(o => o.Date == selected)?.Kind
                ?? (selected < session ? "past" : selected > session ? "forward" : "today");

        var (dashboard, fromCache, isPending) = await liveService.GetDashboardAsync(
            cancellationToken,
            loadAll,
            selected,
            forceRefresh: fresh == true);

        // Panel cevabını canlı fiyat çağrılarıyla bekletme. Ana tablo hemen
        // açılır; görünür satırların fiyatları tarayıcıdaki ayrı 30 sn'lik
        // kotasyon döngüsünde yenilenir.

        // Öğle sonrası görünüm, sabah biriken fiyat/hacim verisine ek olarak
        // seçilen günün makro haber özetini de yükler. Haber tek başına Al
        // üretmez; sadece planın neden/not alanına yansır.
        if (!isPending && intradayPlanModes.Contains(kind))
        {
            try
            {
                using var newsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                newsCts.CancelAfter(TimeSpan.FromSeconds(8));
                dashboard.MacroNews = await macroNewsImpactService.GetImpactAsync(newsCts.Token, selected);
            }
            catch (Exception)
            {
                // Haber yüklenemezse teknik plan çalışmaya devam eder.
            }
        }

        IReadOnlyList<IntradaySignalChangeDto> todayChanges = Array.Empty<IntradaySignalChangeDto>();
        if (!isPending && (kind == "today" || intradayPlanModes.Contains(kind)))
        {
            try
            {
                using var dbCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                dbCts.CancelAfter(TimeSpan.FromMilliseconds(800));

                if (BistMarketHours.IsSessionOpen() && dashboard.Results.Count > 0)
                {
                    await intradaySignalTracker.TrackAsync(dashboard.Results, dbCts.Token);
                }

                todayChanges = await intradaySignalTracker.GetTodayChangesAsync(dbCts.Token);
            }
            catch (Exception)
            {
                todayChanges = Array.Empty<IntradaySignalChangeDto>();
            }
        }

        var onlyKatilim = loadAll
            ? (onlyParticipationCompliant ?? false)
            : true;

        var response = LiveDashboardMapper.Map(
            dashboard,
            fromCache,
            onlyKatilim,
            filter,
            todayChanges,
            BistMarketHours.IsSessionOpen(),
            selectedControlDate: selected,
            controlKind: kind);

        response.AllStocksLoaded = loadAll;
        response.IsPending = isPending;

        if (!isPending && dashboard.Results.Count == 0)
        {
            response.HasError = true;
            response.ErrorMessage = "Hisse verisi alınamadı. Ağ veya veri sağlayıcı sorununu kontrol edin.";
        }

        if (isPending)
        {
            response.HasError = false;
            response.ErrorMessage = null;
        }

        return Results.Json(response);
    }
    catch (OperationCanceledException)
    {
        return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
    }
    catch (Exception exception)
    {
        loggerFactory.CreateLogger("LiveDashboardApi").LogError(exception, "Canli dashboard API hatasi.");
        return Results.Json(new LiveDashboardResponse
        {
            AnalyzedAt = DateTime.Now,
            MarketDataDate = DateTime.Today,
            FromCache = false,
            HasError = true,
            ErrorMessage = "Panel verisi yüklenemedi. Biraz sonra tekrar deneyin."
        });
    }
});

// eski live endpoint gövdesi kaldırıldı — aşağıda duplicate olmasın

static void EnsureIntradaySqliteSchema(AnalyzerDbContext dbContext)
{
    dbContext.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS "IntradaySignalChanges" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_IntradaySignalChanges" PRIMARY KEY AUTOINCREMENT,
            "Symbol" TEXT NOT NULL,
            "SessionDate" TEXT NOT NULL,
            "ChangedAt" TEXT NOT NULL,
            "PreviousRecommendation" TEXT NOT NULL,
            "NewRecommendation" TEXT NOT NULL,
            "PreviousScore" INTEGER NOT NULL,
            "NewScore" INTEGER NOT NULL,
            "ClosePrice" REAL NOT NULL
        );
        CREATE TABLE IF NOT EXISTS "IntradaySignalStates" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_IntradaySignalStates" PRIMARY KEY AUTOINCREMENT,
            "Symbol" TEXT NOT NULL,
            "SessionDate" TEXT NOT NULL,
            "Recommendation" TEXT NOT NULL,
            "Score" INTEGER NOT NULL,
            "ClosePrice" REAL NOT NULL,
            "UpdatedAt" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_IntradaySignalStates_Symbol_SessionDate"
            ON "IntradaySignalStates" ("Symbol", "SessionDate");
        CREATE INDEX IF NOT EXISTS "IX_IntradaySignalChanges_SessionDate_ChangedAt"
            ON "IntradaySignalChanges" ("SessionDate", "ChangedAt");
        """);
}

static void EnsureIntradaySqlServerSchema(AnalyzerDbContext dbContext)
{
    dbContext.Database.ExecuteSqlRaw("""
        IF OBJECT_ID(N'[IntradaySignalChanges]', N'U') IS NULL
        BEGIN
            CREATE TABLE [IntradaySignalChanges] (
                [Id] int NOT NULL IDENTITY,
                [Symbol] nvarchar(20) NOT NULL,
                [SessionDate] datetime2 NOT NULL,
                [ChangedAt] datetime2 NOT NULL,
                [PreviousRecommendation] nvarchar(50) NOT NULL,
                [NewRecommendation] nvarchar(50) NOT NULL,
                [PreviousScore] int NOT NULL,
                [NewScore] int NOT NULL,
                [ClosePrice] decimal(18,4) NOT NULL,
                CONSTRAINT [PK_IntradaySignalChanges] PRIMARY KEY ([Id])
            );
        END;

        IF OBJECT_ID(N'[IntradaySignalStates]', N'U') IS NULL
        BEGIN
            CREATE TABLE [IntradaySignalStates] (
                [Id] int NOT NULL IDENTITY,
                [Symbol] nvarchar(20) NOT NULL,
                [SessionDate] datetime2 NOT NULL,
                [Recommendation] nvarchar(50) NOT NULL,
                [Score] int NOT NULL,
                [ClosePrice] decimal(18,4) NOT NULL,
                [UpdatedAt] datetime2 NOT NULL,
                CONSTRAINT [PK_IntradaySignalStates] PRIMARY KEY ([Id])
            );
        END;

        IF NOT EXISTS (
            SELECT 1 FROM sys.indexes
            WHERE name = N'IX_IntradaySignalChanges_SessionDate_ChangedAt'
              AND object_id = OBJECT_ID(N'[IntradaySignalChanges]'))
        BEGIN
            CREATE INDEX [IX_IntradaySignalChanges_SessionDate_ChangedAt]
                ON [IntradaySignalChanges] ([SessionDate], [ChangedAt]);
        END;

        IF NOT EXISTS (
            SELECT 1 FROM sys.indexes
            WHERE name = N'IX_IntradaySignalStates_Symbol_SessionDate'
              AND object_id = OBJECT_ID(N'[IntradaySignalStates]'))
        BEGIN
            CREATE UNIQUE INDEX [IX_IntradaySignalStates_Symbol_SessionDate]
                ON [IntradaySignalStates] ([Symbol], [SessionDate]);
        END;
        """);
}

if (enableHangfire && enableHangfireServer)
{
    try
    {
        var syncCron = app.Configuration["Hangfire:DailySyncCron"] ?? "0 19 * * 1-5";
        var syncTradingDays = app.Configuration.GetValue("Hangfire:SyncTradingDays", 260);

        var recurringJobManager = app.Services.GetRequiredService<IRecurringJobManager>();
        recurringJobManager.AddOrUpdate<DailyMarketDataSyncJob>(
            "daily-market-data-sync",
            job => job.RunAsync(syncTradingDays),
            syncCron);
    }
    catch (Exception exception)
    {
        app.Logger.LogWarning(exception, "Hangfire recurring job could not be registered.");
    }
}

if (app.Configuration.GetValue("LocalApp:OpenBrowserOnStart", false) && !isAzureAppService)
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try
        {
            Process.Start(new ProcessStartInfo(localAppUrl)
            {
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            app.Logger.LogWarning(exception, "Could not open browser for {Url}.", localAppUrl);
        }
    });
}

try
{
    app.Run();
}
catch (IOException exception) when (exception.Message.Contains("address already in use", StringComparison.OrdinalIgnoreCase) ||
                                    exception.Message.Contains("Only one usage of each socket address", StringComparison.OrdinalIgnoreCase) ||
                                    exception.InnerException is System.Net.Sockets.SocketException)
{
    app.Logger.LogCritical(
        exception,
        "Port kullanimda. Onceki Analyzer surecini kapatip tekrar deneyin. Adres: {Url}",
        localAppUrl);
}
catch (Exception exception)
{
    app.Logger.LogCritical(exception, "Uygulama baslatma/calisma hatasi.");
}
