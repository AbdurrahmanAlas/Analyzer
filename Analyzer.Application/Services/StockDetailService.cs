using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;

namespace Analyzer.Application.Services;

public sealed class StockDetailService : IStockDetailService
{
    private const int TradingDays = 260;

    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IParticipationComplianceProvider _participationComplianceProvider;

    public StockDetailService(
        IMarketDataProvider marketDataProvider,
        IParticipationComplianceProvider participationComplianceProvider)
    {
        _marketDataProvider = marketDataProvider;
        _participationComplianceProvider = participationComplianceProvider;
    }

    public async Task<StockDetailDashboard?> GetAsync(
        string symbol,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var stocks = await _marketDataProvider.GetTrackedStocksAsync(cancellationToken);
            var stock = stocks.FirstOrDefault(x =>
                string.Equals(x.Symbol, symbol, StringComparison.OrdinalIgnoreCase));

            if (stock is null)
            {
                return null;
            }

            var prices = await _marketDataProvider.GetHistoricalPricesAsync(
                stock,
                TradingDays,
                cancellationToken);
            var orderedPrices = prices
                .OrderBy(x => x.Date)
                .ToList();

            if (orderedPrices.Count == 0)
            {
                return null;
            }

            var closes = orderedPrices.Select(x => x.Close).ToList();
            var ema50Series = CalculateEmaSeries(closes, 50);
            var ema200Series = CalculateEmaSeries(closes, 200);
            for (var i = 0; i < orderedPrices.Count; i++)
            {
                // Is Yatirim Open alani AOF (ortalama); referans acilis = onceki kapanis.
                orderedPrices[i].Open = i > 0 ? orderedPrices[i - 1].Close : orderedPrices[i].Close;
            }

            var chartPoints = orderedPrices
                .Select((price, index) => new StockPriceChartPoint
                {
                    Date = price.Date,
                    Close = price.Close,
                    Ema50 = Math.Round(ema50Series[index], 2),
                    Ema200 = Math.Round(ema200Series[index], 2),
                    Volume = price.Volume
                })
                .ToList();
            var latest = orderedPrices[^1];
            var previousClose = orderedPrices.Count > 1 ? orderedPrices[^2].Close : latest.Close;
            var sessionOpen = latest.Open;

            return new StockDetailDashboard
            {
                Symbol = stock.Symbol,
                Name = stock.Name,
                Sector = stock.Sector,
                LatestDate = latest.Date,
                LatestOpen = Math.Round(sessionOpen, 2),
                LatestHigh = Math.Round(latest.High, 2),
                LatestLow = Math.Round(latest.Low, 2),
                LatestClose = Math.Round(latest.Close, 2),
                PreviousClose = Math.Round(previousClose, 2),
                PeriodHigh = orderedPrices.Max(x => x.High),
                PeriodLow = orderedPrices.Min(x => x.Low),
                MonthlyPerformancePercent = Math.Round(CalculatePerformance(closes, 22), 2),
                AverageVolume = Math.Round((decimal)orderedPrices.TakeLast(20).Average(x => x.Volume), 0),
                ParticipationCompliance = _participationComplianceProvider.GetBySymbol(stock.Symbol),
                ChartPoints = chartPoints,
                RecentPrices = orderedPrices
                    .OrderByDescending(x => x.Date)
                    .Take(15)
                    .ToList()
            };
        }
        catch
        {
            return null;
        }
    }

    private static IReadOnlyList<decimal> CalculateEmaSeries(IReadOnlyList<decimal> values, int period)
    {
        if (values.Count == 0)
        {
            return Array.Empty<decimal>();
        }

        var multiplier = 2m / (period + 1);
        var ema = values[0];
        var series = new List<decimal>(values.Count);

        foreach (var value in values)
        {
            ema = ((value - ema) * multiplier) + ema;
            series.Add(ema);
        }

        return series;
    }

    private static decimal CalculatePerformance(IReadOnlyList<decimal> closes, int tradingDays)
    {
        if (closes.Count <= tradingDays)
        {
            return 0;
        }

        var start = closes[closes.Count - 1 - tradingDays];
        var end = closes[^1];

        if (start == 0)
        {
            return 0;
        }

        return ((end - start) / start) * 100;
    }
}
