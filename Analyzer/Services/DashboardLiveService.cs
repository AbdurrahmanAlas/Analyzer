using System.Text.Json;
using Analyzer.Application;
using Analyzer.Application.Interfaces;
using Analyzer.Application.MarketData;
using Analyzer.Application.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Analyzer.Services;

public sealed class DashboardLiveService : IDashboardLiveService
{
    private const string CacheKeyKatilim = "live-dashboard-v59-control";
    private const string CacheKeyAll = "live-dashboard-v59-all-stocks";
    private const int ParticipationAnalyzeTimeoutSeconds = 58;
    private const int AllStocksAnalyzeTimeoutSeconds = 58;

    private static readonly SemaphoreSlim KatilimLock = new(1, 1);
    private static readonly SemaphoreSlim AllStocksLock = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = null
    };

    private readonly IMemoryCache _cache;
    private readonly IInstantQuoteService _instantQuoteService;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DashboardLiveService> _logger;
    private readonly string _diskDir;

    public DashboardLiveService(
        IMemoryCache cache,
        IInstantQuoteService instantQuoteService,
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<DashboardLiveService> logger)
    {
        _cache = cache;
        _instantQuoteService = instantQuoteService;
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
        DateTime? asOfDate = null,
        bool forceRefresh = false)
    {
        var cacheSeconds = Math.Clamp(_configuration.GetValue("LiveRefresh:CacheSeconds", 180), 10, 600);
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
                ? (isPast ? $"all-v56-{selected:yyyyMMdd}.json" : "all-v56.json")
                : (isPast ? $"katilim-v56-{selected:yyyyMMdd}.json" : "katilim-v56.json"));

        if (forceRefresh)
        {
            _cache.Remove(cacheKey);
        }

        if (!forceRefresh && TryGetCached(cacheKey, out var cached, requireCompleteParticipation: !includeAllStocks) &&
            IsCurrentEnough(cached!, selected, isPast))
        {
            return (cached!, true, false);
        }

        if (!forceRefresh && !isPast)
        {
            var disk = TryReadDisk(diskPath);
            if (disk is not null && disk.Results.Count > 0 &&
                IsCurrentEnough(disk, selected, isPast) &&
                (includeAllStocks || IsParticipationLoadComplete(disk)))
            {
                _cache.Set(cacheKey, disk, TimeSpan.FromSeconds(cacheSeconds));
                KickBackgroundRefresh(includeAllStocks, cacheKey, diskPath, cacheSeconds, refreshLock, analyzeAsOf);
                return (disk, true, false);
            }

            // Son iyi tablo elde varsa, yeni analiz henüz gelmemiş olsa bile
            // kullanıcıyı boş ekranla bırakma. Eski ama dolu tabloyu gösterip
            // arka planda yenilemeyi sürdür.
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
            if (TryGetCached(cacheKey, out cached, requireCompleteParticipation: !includeAllStocks) &&
                IsCurrentEnough(cached!, selected, isPast))
            {
                return (cached!, true, false);
            }

            _logger.LogWarning("Dashboard kilit zaman asimi.");
            return (EmptyPendingDashboard(), false, false);
        }

        try
        {
            if (TryGetCached(cacheKey, out cached, requireCompleteParticipation: !includeAllStocks) &&
                IsCurrentEnough(cached!, selected, isPast))
            {
                return (cached!, true, false);
            }

            using var scope = _scopeFactory.CreateScope();
            var analysis = scope.ServiceProvider.GetRequiredService<IStockAnalysisService>();

            var analyzeTimeoutSeconds = includeAllStocks
                ? AllStocksAnalyzeTimeoutSeconds
                : ParticipationAnalyzeTimeoutSeconds;
            using var analyzeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            analyzeCts.CancelAfter(TimeSpan.FromSeconds(analyzeTimeoutSeconds));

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

            if (!includeAllStocks && !IsParticipationLoadComplete(dashboard))
            {
                dashboard = await TryCompleteParticipationFromAllStocksAsync(
                    scope,
                    dashboard,
                    analyzeAsOf,
                    cancellationToken);
            }

            dashboard.AnalyzedAt = DateTime.Now;
            dashboard.MacroNews = PendingNewsPlaceholder();

            if (ShouldPersistDashboard(dashboard, includeAllStocks) &&
                IsCurrentEnough(dashboard, selected, isPast))
            {
                _cache.Set(cacheKey, dashboard, TimeSpan.FromSeconds(cacheSeconds));
                TryWriteDisk(diskPath, dashboard);
            }

            return (dashboard, false, false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Dashboard analizi basarisiz.");
            if (TryGetCached(cacheKey, out cached, requireCompleteParticipation: !includeAllStocks) &&
                IsCurrentEnough(cached!, selected, isPast))
            {
                return (cached!, true, false);
            }

            var staleDisk = TryReadDisk(diskPath);
            if (staleDisk is not null && staleDisk.Results.Count > 0)
            {
                _cache.Set(cacheKey, staleDisk, TimeSpan.FromSeconds(cacheSeconds));
                return (staleDisk, true, false);
            }

            return (EmptyPendingDashboard(), false, false);
        }
        finally
        {
            refreshLock.Release();
        }
    }

    private bool TryGetCached(
        string cacheKey,
        out StockAnalysisDashboard? cached,
        bool requireCompleteParticipation = false)
    {
        if (_cache.TryGetValue(cacheKey, out StockAnalysisDashboard? hit) &&
            hit is not null &&
            hit.Results.Count > 0 &&
            (!requireCompleteParticipation || IsParticipationLoadComplete(hit)))
        {
            cached = hit;
            return true;
        }

        cached = null;
        return false;
    }

    private static bool IsParticipationLoadComplete(StockAnalysisDashboard dashboard) =>
        dashboard.Results.Count >= BistParticipationComplianceCatalog.MinimumLoadedCount;

    private static bool ShouldPersistDashboard(StockAnalysisDashboard dashboard, bool includeAllStocks) =>
        dashboard.Results.Count > 0 &&
        (includeAllStocks || IsParticipationLoadComplete(dashboard));

    private static bool IsCurrentEnough(
        StockAnalysisDashboard dashboard,
        DateTime selectedDate,
        bool isPast)
    {
        if (isPast)
        {
            return true;
        }

        if (!BistMarketHours.IsSessionOpen())
        {
            // Piyasa öncesinde eski disk önbelleğini "dün" diye sunma.
            // Her bir hisse son tamamlanan seansın mumunu taşımalıdır; aksi
            // halde ekran, başlıkta 20.08 yazıp 19.08 kapanışını gösterebilir.
            var latestCompleted = BistMarketHours.GetLatestCompletedTradingSessionDate();
            return dashboard.Results.Count > 0 &&
                dashboard.Results.All(r => r.AnalysisDate.Date >= latestCompleted);
        }

        // Seans açıldıktan sonra önceki işlem gününün (ör. Cuma) verisi canlı
        // diye gösterilmez. Yahoo/sağlayıcı bugünün mumunu verene kadar panel
        // hazırlanıyor durumuna geçer.
        return dashboard.AnalysisDate.Date >= selectedDate.Date;
    }

    public async Task RefreshLiveDisplayQuotesAsync(
        StockAnalysisDashboard dashboard,
        CancellationToken cancellationToken = default)
    {
        if (!BistMarketHours.IsSessionOpen() || dashboard.Results.Count == 0)
        {
            return;
        }

        // Analiz mumları ile ekran fiyatı farklı sağlayıcılardan veya farklı
        // dakikalardan gelebilir. Gün % mutlaka aynı Yahoo kotasyonundaki
        // önceki kapanış + son fiyattan hesaplanır; açılış alanında da bu baz
        // gösterilir. Böylece karışık mumlardan sahte yüzde üretilmez.
        await Parallel.ForEachAsync(
            dashboard.Results,
            new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = cancellationToken },
            async (result, ct) =>
            {
                var key = $"display-quote-v1-{result.Symbol}";
                if (!_cache.TryGetValue(key, out InstantQuoteResponse? quote))
                {
                    try
                    {
                        quote = await _instantQuoteService.GetLiveQuoteAsync(result.Symbol, ct);
                        if (quote is not null)
                        {
                            _cache.Set(key, quote, TimeSpan.FromSeconds(20));
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch
                    {
                        return;
                    }
                }

                if (quote is null || quote.Close <= 0 || quote.PreviousClose <= 0)
                {
                    return;
                }

                result.Close = quote.Close;
                result.Open = quote.PreviousClose;
                result.PreviousClose = quote.PreviousClose;
                result.SessionOpenPrice = quote.SessionOpen > 0 ? quote.SessionOpen : null;
                result.LiveSessionVolume = quote.SessionVolume > 0 ? quote.SessionVolume : null;
                result.SessionDayChangePercent = quote.SessionDayChangePercent;
                result.AnalysisDate = BistMarketHours.GetSessionDate();
                result.IsTodayBar = true;
            });

        dashboard.AnalyzedAt = DateTime.Now;
    }

    private async Task<StockAnalysisDashboard> TryCompleteParticipationFromAllStocksAsync(
        IServiceScope scope,
        StockAnalysisDashboard partial,
        DateTime? analyzeAsOf,
        CancellationToken cancellationToken)
    {
        if (IsParticipationLoadComplete(partial))
        {
            return partial;
        }

        _logger.LogWarning(
            "Katilim paneli eksik ({Count}/{Min}). Tum listeden tamamlaniyor.",
            partial.Results.Count,
            BistParticipationComplianceCatalog.MinimumLoadedCount);

        var analysis = scope.ServiceProvider.GetRequiredService<IStockAnalysisService>();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(AllStocksAnalyzeTimeoutSeconds));

        StockAnalysisDashboard full;
        try
        {
            full = await analysis.AnalyzeAsync(
                cts.Token,
                participationOnly: false,
                asOfDate: analyzeAsOf);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Katilim tamamlama (tum liste) basarisiz.");
            return partial;
        }

        var compliant = full.Results
            .Where(x => x.ParticipationCompliance.IsCompliant)
            .ToList();

        if (compliant.Count <= partial.Results.Count)
        {
            return partial;
        }

        _logger.LogInformation(
            "Katilim paneli tamamlandi: {Partial} -> {Full} hisse.",
            partial.Results.Count,
            compliant.Count);

        return new StockAnalysisDashboard
        {
            AnalysisDate = full.AnalysisDate,
            AnalyzedAt = DateTime.Now,
            Results = compliant,
            MacroNews = partial.MacroNews ?? full.MacroNews
        };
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
                var timeoutSeconds = includeAllStocks
                    ? AllStocksAnalyzeTimeoutSeconds
                    : ParticipationAnalyzeTimeoutSeconds;
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
                var dashboard = await analysis.AnalyzeAsync(
                    cts.Token,
                    participationOnly: !includeAllStocks,
                    asOfDate: analyzeAsOf);

                if (!includeAllStocks && !IsParticipationLoadComplete(dashboard))
                {
                    dashboard = await TryCompleteParticipationFromAllStocksAsync(
                        scope,
                        dashboard,
                        analyzeAsOf,
                        CancellationToken.None);
                }

                dashboard.AnalyzedAt = DateTime.Now;
                dashboard.MacroNews = PendingNewsPlaceholder();
                var selected = analyzeAsOf ?? BistMarketHours.GetSessionDate();
                if (ShouldPersistDashboard(dashboard, includeAllStocks) &&
                    IsCurrentEnough(dashboard, selected, analyzeAsOf.HasValue))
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
