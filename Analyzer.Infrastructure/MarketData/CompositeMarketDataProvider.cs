using Analyzer.Application.Interfaces;
using Analyzer.Application;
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
        // Seans içindeki analiz, dünkü kapanışla yapılmamalı. Yahoo'nun günlük
        // mumunda bugünün verisi varsa onu önceliklendir; yoksa güvenli yedeğe düş.
        IReadOnlyList<StockPrice> yahooPrices = Array.Empty<StockPrice>();
        if (BistMarketHours.IsSessionOpen())
        {
            try
            {
                using var yahooCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                yahooCts.CancelAfter(TimeSpan.FromSeconds(8));
                yahooPrices = await _yahooProvider.GetHistoricalPricesAsync(stock, tradingDays, yahooCts.Token);

                if (HasCurrentSessionBar(yahooPrices))
                {
                    return yahooPrices;
                }
            }
            catch
            {
                // Yahoo erişilemezse İş Yatırım yedeği denenir.
            }
        }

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

            // Yetersiz veya boş: Yahoo yedeği dene; en güncel sonucu kullan.
            try
            {
                using var yahooCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                yahooCts.CancelAfter(TimeSpan.FromSeconds(8));

                if (yahooPrices.Count == 0)
                {
                    yahooPrices = await _yahooProvider.GetHistoricalPricesAsync(
                        stock,
                        tradingDays,
                        yahooCts.Token);
                }

                if (yahooPrices.Count > 0 &&
                    (isYatirimPrices.Count == 0 ||
                     yahooPrices[^1].Date.Date > isYatirimPrices[^1].Date.Date ||
                     (BistMarketHours.IsSessionOpen() && HasCurrentSessionBar(yahooPrices))))
                {
                    return yahooPrices;
                }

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

    private static bool HasCurrentSessionBar(IReadOnlyList<StockPrice> prices) =>
        prices.Count > 0 && prices[^1].Date.Date >= BistMarketHours.GetSessionDate();
}
