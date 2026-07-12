using Analyzer.Application.Interfaces;
using Analyzer.Application.MarketData;
using Analyzer.Application.Models;
using Analyzer.Domain.Entities;

namespace Analyzer.Infrastructure.MarketData;

public sealed class MockBistMarketDataProvider : IMarketDataProvider
{
    public Task<IReadOnlyList<BistStockDefinition>> GetTrackedStocksAsync(
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(BistTrackedStocks.All);
    }

    public Task<IReadOnlyList<StockPrice>> GetHistoricalPricesAsync(
        BistStockDefinition stock,
        int tradingDays,
        CancellationToken cancellationToken = default)
    {
        var random = new Random(GetStableSeed(stock.Symbol));
        var sectorBias = GetSectorBias(stock.Sector);
        var basePrice = 18m + (GetStableSeed(stock.Symbol) % 180);
        var price = basePrice;
        var stockEntity = new Stock
        {
            Id = BistTrackedStocks.GetStockId(stock.Symbol),
            Symbol = stock.Symbol,
            Name = stock.Name
        };
        var prices = new List<StockPrice>(tradingDays);
        var tradingDates = GetRecentTradingDates(DateTime.Today, tradingDays);

        for (var i = 0; i < tradingDays; i++)
        {
            var cycle = (decimal)Math.Sin((i + GetStableSeed(stock.Symbol) % 30) / 12d) * 0.012m;
            var dailyChangePercent = sectorBias + cycle + (((decimal)random.NextDouble() - 0.48m) * 0.035m);
            var open = price * (1 + (((decimal)random.NextDouble() - 0.5m) * 0.01m));
            price = Math.Max(1m, price * (1 + dailyChangePercent));
            var close = price;
            var high = Math.Max(open, close) * (1 + ((decimal)random.NextDouble() * 0.025m));
            var low = Math.Min(open, close) * (1 - ((decimal)random.NextDouble() * 0.025m));
            var baseVolume = 700_000 + (GetStableSeed(stock.Symbol) % 8_000_000);
            var volumeMultiplier = 0.75m + ((decimal)random.NextDouble() * 0.9m);

            if (i > tradingDays - 15 && dailyChangePercent > 0.01m)
            {
                volumeMultiplier += 0.35m;
            }

            prices.Add(new StockPrice
            {
                StockId = stockEntity.Id,
                Stock = stockEntity,
                Date = tradingDates[i],
                Open = Math.Round(open, 2),
                High = Math.Round(high, 2),
                Low = Math.Round(low, 2),
                Close = Math.Round(close, 2),
                Volume = (long)(baseVolume * volumeMultiplier)
            });
        }

        return Task.FromResult<IReadOnlyList<StockPrice>>(prices);
    }

    private static IReadOnlyList<DateTime> GetRecentTradingDates(DateTime endDate, int tradingDays)
    {
        var dates = new List<DateTime>(tradingDays);
        var currentDate = GetLatestTradingDay(endDate);

        while (dates.Count < tradingDays)
        {
            if (currentDate.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
            {
                dates.Add(currentDate);
            }

            currentDate = currentDate.AddDays(-1);
        }

        dates.Reverse();
        return dates;
    }

    private static DateTime GetLatestTradingDay(DateTime date)
    {
        var currentDate = date.Date;

        while (currentDate.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            currentDate = currentDate.AddDays(-1);
        }

        return currentDate;
    }

    private static decimal GetSectorBias(string sector)
    {
        return sector switch
        {
            "Enerji" => 0.0018m,
            "Savunma" => 0.0015m,
            "Ulastirma" => 0.0012m,
            "Banka" => 0.0009m,
            "Perakende" => 0.0006m,
            "Telekom" => 0.0004m,
            "Metal" => -0.0002m,
            "GYO" => -0.0005m,
            _ => 0.0003m
        };
    }

    private static int GetStableSeed(string value)
    {
        var hash = 17;

        foreach (var character in value)
        {
            hash = (hash * 31) + character;
        }

        return Math.Abs(hash);
    }
}
