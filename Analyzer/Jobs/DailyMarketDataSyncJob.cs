using Analyzer.Application.Interfaces;

namespace Analyzer.Jobs;

public sealed class DailyMarketDataSyncJob
{
    private readonly IMarketDataSyncService _marketDataSyncService;
    private readonly IAnalysisPersistenceService _analysisPersistenceService;
    private readonly ILogger<DailyMarketDataSyncJob> _logger;

    public DailyMarketDataSyncJob(
        IMarketDataSyncService marketDataSyncService,
        IAnalysisPersistenceService analysisPersistenceService,
        ILogger<DailyMarketDataSyncJob> logger)
    {
        _marketDataSyncService = marketDataSyncService;
        _analysisPersistenceService = analysisPersistenceService;
        _logger = logger;
    }

    public async Task RunAsync(int tradingDays)
    {
        _logger.LogInformation("Daily market data sync started for {TradingDays} trading days.", tradingDays);

        var result = await _marketDataSyncService.SyncAsync(tradingDays);

        _logger.LogInformation(
            "Daily market data sync completed. Stocks: {StockCount}, saved prices: {SavedPriceCount}, warnings: {WarningCount}.",
            result.StockCount,
            result.SavedPriceCount,
            result.Warnings.Count);

        foreach (var warning in result.Warnings)
        {
            _logger.LogWarning("Market data sync warning: {Warning}", warning);
        }

        _logger.LogInformation("Daily analysis persistence started.");

        var analysisResult = await _analysisPersistenceService.PersistLatestAsync();

        _logger.LogInformation(
            "Daily analysis persistence completed. Analyses: {AnalysisCount}, signals: {SignalCount}.",
            analysisResult.AnalysisCount,
            analysisResult.SignalCount);
    }
}
