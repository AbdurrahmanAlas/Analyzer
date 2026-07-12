using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;

namespace Analyzer.Application.Services;

public sealed class MarketDataSyncService : IMarketDataSyncService
{
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IStockRepository _stockRepository;

    public MarketDataSyncService(
        IMarketDataProvider marketDataProvider,
        IStockRepository stockRepository)
    {
        _marketDataProvider = marketDataProvider;
        _stockRepository = stockRepository;
    }

    public async Task<MarketDataSyncResult> SyncAsync(
        int tradingDays = 260,
        CancellationToken cancellationToken = default)
    {
        var startedAt = DateTime.Now;
        var stocks = await _marketDataProvider.GetTrackedStocksAsync(cancellationToken);
        var savedPriceCount = 0;
        var warnings = new List<string>();

        foreach (var stockDefinition in stocks)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var stock = await _stockRepository.UpsertStockAsync(stockDefinition);
                var prices = await _marketDataProvider.GetHistoricalPricesAsync(
                    stockDefinition,
                    tradingDays,
                    cancellationToken);

                if (prices.Count == 0)
                {
                    warnings.Add($"{stockDefinition.Symbol} için fiyat verisi alınamadı.");
                    continue;
                }

                savedPriceCount += await _stockRepository.UpsertPricesAsync(stock.Id, prices);
            }
            catch (Exception exception)
            {
                warnings.Add($"{stockDefinition.Symbol} senkronizasyonu başarısız: {exception.Message}");
            }
        }

        return new MarketDataSyncResult
        {
            StartedAt = startedAt,
            CompletedAt = DateTime.Now,
            RequestedTradingDays = tradingDays,
            StockCount = stocks.Count,
            SavedPriceCount = savedPriceCount,
            Warnings = warnings
        };
    }
}
