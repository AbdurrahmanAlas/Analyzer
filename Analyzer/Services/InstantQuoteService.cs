using Analyzer.Application;
using Analyzer.Application.Interfaces;
using Analyzer.Application.MarketData;
using Analyzer.Application.Models;
using Analyzer.Infrastructure.MarketData;

namespace Analyzer.Services;

public sealed class InstantQuoteService : IInstantQuoteService
{
    private readonly YahooFinanceMarketDataProvider _yahooProvider;
    private readonly IsYatirimMarketDataProvider _isYatirimProvider;

    public InstantQuoteService(
        YahooFinanceMarketDataProvider yahooProvider,
        IsYatirimMarketDataProvider isYatirimProvider)
    {
        _yahooProvider = yahooProvider;
        _isYatirimProvider = isYatirimProvider;
    }

    public async Task<InstantQuoteResponse?> GetLiveQuoteAsync(
        string symbol,
        CancellationToken cancellationToken = default)
    {
        var normalized = symbol.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(8));

            var yahoo = await _yahooProvider.TryGetLiveSessionQuoteAsync(normalized, cts.Token);
            if (yahoo is not null)
            {
                return new InstantQuoteResponse
                {
                    Symbol = normalized,
                    Close = yahoo.Value.Price,
                    PreviousClose = yahoo.Value.PreviousClose,
                    SessionOpen = yahoo.Value.Open,
                    SessionVolume = yahoo.Value.Volume,
                    SessionDayChangePercent = yahoo.Value.DayChangePercent,
                    FetchedAt = DateTime.Now,
                    Source = "Yahoo"
                };
            }
        }
        catch
        {
            // Is Yatirim yedegi
        }

        var stock = BistTrackedStocks.All.FirstOrDefault(s =>
            string.Equals(s.Symbol, normalized, StringComparison.OrdinalIgnoreCase));
        if (stock is null)
        {
            return null;
        }

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(8));

            var prices = await _isYatirimProvider.GetHistoricalPricesAsync(stock, 10, cts.Token);
            if (prices.Count < 2)
            {
                return null;
            }

            var latest = prices[^1];
            var previous = prices[^2];
            if (latest.Close <= 0 || previous.Close <= 0)
            {
                return null;
            }

            // Seans açıkken dünkü kapanış yedek fiyat olarak basılmaz.
            var sessionDate = BistMarketHours.GetSessionDate();
            if (BistMarketHours.IsSessionOpen() && latest.Date.Date < sessionDate)
            {
                return null;
            }

            var dayPct = Math.Round((latest.Close - previous.Close) / previous.Close * 100m, 2);
            return new InstantQuoteResponse
            {
                Symbol = normalized,
                Close = latest.Close,
                PreviousClose = previous.Close,
                SessionOpen = latest.Open,
                SessionVolume = latest.Volume,
                SessionDayChangePercent = dayPct,
                FetchedAt = DateTime.Now,
                Source = "IsYatirim"
            };
        }
        catch
        {
            return null;
        }
    }
}
