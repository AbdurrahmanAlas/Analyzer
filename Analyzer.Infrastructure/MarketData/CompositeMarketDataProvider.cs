using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Entities;

namespace Analyzer.Infrastructure.MarketData;

public sealed class CompositeMarketDataProvider : IMarketDataProvider
{
    private const int MinimumUsableTradingDays = 50;

    private readonly IsYatirimMarketDataProvider _isYatirimProvider;
    private readonly YahooFinanceMarketDataProvider _yahooProvider;

    public CompositeMarketDataProvider(
        IsYatirimMarketDataProvider isYatirimProvider,
        YahooFinanceMarketDataProvider yahooProvider)
    {
        _isYatirimProvider = isYatirimProvider;
        _yahooProvider = yahooProvider;
    }

    public Task<IReadOnlyList<BistStockDefinition>> GetTrackedStocksAsync(
        CancellationToken cancellationToken = default)
    {
        return _isYatirimProvider.GetTrackedStocksAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<StockPrice>> GetHistoricalPricesAsync(
        BistStockDefinition stock,
        int tradingDays,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var isYatirimPrices = await _isYatirimProvider.GetHistoricalPricesAsync(
                stock,
                tradingDays,
                cancellationToken);

            if (isYatirimPrices.Count >= MinimumUsableTradingDays)
            {
                return isYatirimPrices;
            }

            // Yetersiz veya bos: Yahoo yedegi dene; en iyi sonucu kullan.
            try
            {
                using var yahooCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                yahooCts.CancelAfter(TimeSpan.FromSeconds(8));

                var yahooPrices = await _yahooProvider.GetHistoricalPricesAsync(
                    stock,
                    tradingDays,
                    yahooCts.Token);

                if (yahooPrices.Count >= MinimumUsableTradingDays)
                {
                    return yahooPrices;
                }

                if (yahooPrices.Count > isYatirimPrices.Count)
                {
                    return yahooPrices;
                }
            }
            catch
            {
                // Yahoo basarisiz — Is Yatirim ne verdiyse onu kullan.
            }

            return isYatirimPrices;
        }
        catch
        {
            return Array.Empty<StockPrice>();
        }
    }
}
