using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Analyzer.Services;

public sealed class DashboardLiveService : IDashboardLiveService
{
    private const string CacheKey = "live-dashboard-v27-green-metrics";

    private readonly IMemoryCache _cache;
    private readonly IStockAnalysisService _stockAnalysisService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<DashboardLiveService> _logger;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public DashboardLiveService(
        IMemoryCache cache,
        IStockAnalysisService stockAnalysisService,
        IConfiguration configuration,
        ILogger<DashboardLiveService> logger)
    {
        _cache = cache;
        _stockAnalysisService = stockAnalysisService;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<(StockAnalysisDashboard Dashboard, bool FromCache)> GetDashboardAsync(
        CancellationToken cancellationToken = default)
    {
        var cacheSeconds = Math.Clamp(_configuration.GetValue("LiveRefresh:CacheSeconds", 180), 30, 600);

        if (_cache.TryGetValue(CacheKey, out StockAnalysisDashboard? cached) && cached is not null)
        {
            return (cached, true);
        }

        await _refreshLock.WaitAsync(cancellationToken);

        try
        {
            if (_cache.TryGetValue(CacheKey, out cached) && cached is not null)
            {
                return (cached, true);
            }

            try
            {
                var dashboard = await _stockAnalysisService.AnalyzeAsync(cancellationToken);
                dashboard.AnalyzedAt = DateTime.Now;
                _cache.Set(CacheKey, dashboard, TimeSpan.FromSeconds(cacheSeconds));
                return (dashboard, false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Dashboard analizi basarisiz oldu.");

                // Son basarili onbellek varsa onu kullan; yoksa bos panel dondur, uygulamayi dusurme.
                if (_cache.TryGetValue(CacheKey, out cached) && cached is not null)
                {
                    return (cached, true);
                }

                return (new StockAnalysisDashboard
                {
                    AnalysisDate = DateTime.Today,
                    AnalyzedAt = DateTime.Now
                }, false);
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }
}
