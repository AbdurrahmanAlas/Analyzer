using System.Text.Json;
using Analyzer.Application;
using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Analyzer.Services;

public sealed class DashboardLiveService : IDashboardLiveService
{
    private const string CacheKeyKatilim = "live-dashboard-v53-control";
    private const string CacheKeyAll = "live-dashboard-v53-all-stocks";

    private static readonly SemaphoreSlim KatilimLock = new(1, 1);
    private static readonly SemaphoreSlim AllStocksLock = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = null
    };

    private readonly IMemoryCache _cache;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DashboardLiveService> _logger;
    private readonly string _diskDir;

    public DashboardLiveService(
        IMemoryCache cache,
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<DashboardLiveService> logger)
    {
        _cache = cache;
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
        _diskDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Analyzer",
            "dashboard-cache");
    }

    public async Task<(StockAnalysisDashboard Dashboard, bool FromCache, bool IsPending)> GetDashboardAsync(
        CancellationToken cancellationToken = default,
        bool includeAllStocks = false,
        DateTime? asOfDate = null)
    {
        var cacheSeconds = Math.Clamp(_configuration.GetValue("LiveRefresh:CacheSeconds", 180), 30, 600);
        var session = BistMarketHours.GetControlDateOptions().First(o => o.Kind == "today").Date;
        var selected = asOfDate?.Date ?? session;
        var isPast = selected < session;
        var analyzeAsOf = isPast ? selected : (DateTime?)null;

        var cacheKey = includeAllStocks
            ? (isPast ? $"{CacheKeyAll}-asof-{selected:yyyyMMdd}" : CacheKeyAll)
            : (isPast ? $"{CacheKeyKatilim}-asof-{selected:yyyyMMdd}" : CacheKeyKatilim);
        var refreshLock = includeAllStocks ? AllStocksLock : KatilimLock;
        var diskPath = Path.Combine(
            _diskDir,
            includeAllStocks
                ? (isPast ? $"all-v53-{selected:yyyyMMdd}.json" : "all-v53.json")
                : (isPast ? $"katilim-v53-{selected:yyyyMMdd}.json" : "katilim-v53.json"));

        if (TryGetCached(cacheKey, out var cached))
        {
            return (cached!, true, false);
        }

        if (!isPast)
        {
            var disk = TryReadDisk(diskPath);
            if (disk is not null && disk.Results.Count > 0)
            {
                _cache.Set(cacheKey, disk, TimeSpan.FromSeconds(cacheSeconds));
                KickBackgroundRefresh(includeAllStocks, cacheKey, diskPath, cacheSeconds, refreshLock, analyzeAsOf);
                return (disk, true, false);
            }
        }

        var lockTaken = await refreshLock.WaitAsync(TimeSpan.FromSeconds(45), cancellationToken);
        if (!lockTaken)
        {
            if (TryGetCached(cacheKey, out cached))
            {
                return (cached!, true, false);
            }

            _logger.LogWarning("Dashboard kilit zaman asimi.");
            return (EmptyPendingDashboard(), false, false);
        }

        try
        {
            if (TryGetCached(cacheKey, out cached))
            {
                return (cached!, true, false);
            }

            using var scope = _scopeFactory.CreateScope();
            var analysis = scope.ServiceProvider.GetRequiredService<IStockAnalysisService>();

            using var analyzeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            analyzeCts.CancelAfter(TimeSpan.FromSeconds(includeAllStocks ? 55 : 40));

            StockAnalysisDashboard dashboard;
            try
            {
                dashboard = await analysis.AnalyzeAsync(
                    analyzeCts.Token,
                    participationOnly: !includeAllStocks,
                    asOfDate: analyzeAsOf);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Dashboard analizi zaman asimina ugradi — bos panel.");
                return (EmptyPendingDashboard(), false, false);
            }

            dashboard.AnalyzedAt = DateTime.Now;
            dashboard.MacroNews = PendingNewsPlaceholder();

            if (dashboard.Results.Count > 0)
            {
                _cache.Set(cacheKey, dashboard, TimeSpan.FromSeconds(cacheSeconds));
                TryWriteDisk(diskPath, dashboard);
            }

            return (dashboard, false, false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Dashboard analizi basarisiz.");
            if (TryGetCached(cacheKey, out cached))
            {
                return (cached!, true, false);
            }

            return (EmptyPendingDashboard(), false, false);
        }
        finally
        {
            refreshLock.Release();
        }
    }

    private bool TryGetCached(string cacheKey, out StockAnalysisDashboard? cached)
    {
        if (_cache.TryGetValue(cacheKey, out StockAnalysisDashboard? hit) &&
            hit is not null &&
            hit.Results.Count > 0)
        {
            cached = hit;
            return true;
        }

        cached = null;
        return false;
    }

    private void KickBackgroundRefresh(
        bool includeAllStocks,
        string cacheKey,
        string diskPath,
        int cacheSeconds,
        SemaphoreSlim refreshLock,
        DateTime? analyzeAsOf)
    {
        _ = Task.Run(async () =>
        {
            if (!await refreshLock.WaitAsync(0))
            {
                return;
            }

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var analysis = scope.ServiceProvider.GetRequiredService<IStockAnalysisService>();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(includeAllStocks ? 55 : 40));
                var dashboard = await analysis.AnalyzeAsync(
                    cts.Token,
                    participationOnly: !includeAllStocks,
                    asOfDate: analyzeAsOf);
                dashboard.AnalyzedAt = DateTime.Now;
                dashboard.MacroNews = PendingNewsPlaceholder();
                if (dashboard.Results.Count > 0)
                {
                    _cache.Set(cacheKey, dashboard, TimeSpan.FromSeconds(cacheSeconds));
                    TryWriteDisk(diskPath, dashboard);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Arka plan yenileme atlandi.");
            }
            finally
            {
                refreshLock.Release();
            }
        });
    }

    private StockAnalysisDashboard? TryReadDisk(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<StockAnalysisDashboard>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Disk dashboard cache okunamadi.");
            return null;
        }
    }

    private void TryWriteDisk(string path, StockAnalysisDashboard dashboard)
    {
        try
        {
            Directory.CreateDirectory(_diskDir);
            var json = JsonSerializer.Serialize(dashboard, JsonOptions);
            File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Disk dashboard cache yazilamadi.");
        }
    }

    private static MacroNewsImpact PendingNewsPlaceholder() => new()
    {
        Stance = "Neutral",
        StanceLabel = "—",
        StanceBadge = "bg-secondary",
        Summary = "Haberler yüklenmedi · butona basınca Google News’ten gelir.",
        FetchedAt = DateTime.Now
    };

    private static StockAnalysisDashboard EmptyPendingDashboard() => new()
    {
        AnalysisDate = DateTime.Today,
        AnalyzedAt = DateTime.Now,
        MacroNews = PendingNewsPlaceholder()
    };
}
