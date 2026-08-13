using System.Text.Json;
using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Analyzer.Services;

public sealed class DashboardLiveService : IDashboardLiveService
{
    private const string CacheKeyKatilim = "live-dashboard-v45-katilim-fast";
    private const string CacheKeyAll = "live-dashboard-v45-all-stocks";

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

    public Task<(StockAnalysisDashboard Dashboard, bool FromCache, bool IsPending)> GetDashboardAsync(
        CancellationToken cancellationToken = default,
        bool includeAllStocks = false)
    {
        var cacheSeconds = Math.Clamp(_configuration.GetValue("LiveRefresh:CacheSeconds", 180), 30, 600);
        var cacheKey = includeAllStocks ? CacheKeyAll : CacheKeyKatilim;
        var refreshLock = includeAllStocks ? AllStocksLock : KatilimLock;
        var diskPath = Path.Combine(_diskDir, includeAllStocks ? "all-v45.json" : "katilim-v45.json");

        if (_cache.TryGetValue(cacheKey, out StockAnalysisDashboard? cached) &&
            cached is not null &&
            cached.Results.Count > 0)
        {
            return Task.FromResult((cached, true, false));
        }

        var disk = TryReadDisk(diskPath);
        if (disk is not null && disk.Results.Count > 0)
        {
            _cache.Set(cacheKey, disk, TimeSpan.FromSeconds(cacheSeconds));
            // Arka planda taze veri (HTTP'yi bekletme)
            KickBackgroundRefresh(includeAllStocks, cacheKey, diskPath, cacheSeconds, refreshLock);
            return Task.FromResult((disk, true, false));
        }

        // Cache yok → hemen pending dön, analiz arka planda
        KickBackgroundRefresh(includeAllStocks, cacheKey, diskPath, cacheSeconds, refreshLock);

        return Task.FromResult((EmptyPendingDashboard(), false, true));
    }

    private void KickBackgroundRefresh(
        bool includeAllStocks,
        string cacheKey,
        string diskPath,
        int cacheSeconds,
        SemaphoreSlim refreshLock)
    {
        _ = Task.Run(async () =>
        {
            if (!await refreshLock.WaitAsync(0))
            {
                return; // zaten çalışıyor
            }

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var analysis = scope.ServiceProvider.GetRequiredService<IStockAnalysisService>();

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(includeAllStocks ? 50 : 18));
                var dashboard = await analysis.AnalyzeAsync(
                    cts.Token,
                    participationOnly: !includeAllStocks);

                dashboard.AnalyzedAt = DateTime.Now;
                dashboard.MacroNews = PendingNewsPlaceholder();

                if (dashboard.Results.Count > 0)
                {
                    _cache.Set(cacheKey, dashboard, TimeSpan.FromSeconds(cacheSeconds));
                    TryWriteDisk(diskPath, dashboard);
                    _logger.LogInformation(
                        "Dashboard arka plan analizi tamam ({Count} hisse, all={All}).",
                        dashboard.Results.Count,
                        includeAllStocks);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Dashboard arka plan analizi basarisiz.");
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
