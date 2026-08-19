using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

public sealed class BacktestService : IBacktestService
{
    private const int HistoricalTradingDays = 420;
    private const int MinimumAnalysisWindow = 220;
    private const decimal RoundTripCostPercent = 0.30m;

    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IParticipationComplianceProvider _participationComplianceProvider;

    public BacktestService(
        IMarketDataProvider marketDataProvider,
        IParticipationComplianceProvider participationComplianceProvider)
    {
        _marketDataProvider = marketDataProvider;
        _participationComplianceProvider = participationComplianceProvider;
    }

    public async Task<BacktestDashboard> RunAsync(
        int horizonTradingDays = 10,
        int minimumScore = 80,
        bool onlyParticipationCompliant = false,
        CancellationToken cancellationToken = default)
    {
        horizonTradingDays = Math.Clamp(horizonTradingDays, 3, 30);
        minimumScore = Math.Clamp(minimumScore, 65, 95);
        var stocks = await _marketDataProvider.GetTrackedStocksAsync(cancellationToken);
        var trades = new List<BacktestTradeResult>();
        using var concurrency = new SemaphoreSlim(8);

        var stockTasks = stocks.Select(async (BistStockDefinition stock) =>
        {
            if (onlyParticipationCompliant &&
                !_participationComplianceProvider.GetBySymbol(stock.Symbol).IsCompliant)
            {
                return (IReadOnlyList<BacktestTradeResult>)Array.Empty<BacktestTradeResult>();
            }

            await concurrency.WaitAsync(cancellationToken);
            try
            {
                var prices = await _marketDataProvider.GetHistoricalPricesAsync(
                    stock,
                    HistoricalTradingDays,
                    cancellationToken);

                var orderedPrices = prices
                    .OrderBy(x => x.Date)
                    .ToList();
                var localTrades = new List<BacktestTradeResult>();

                for (var index = MinimumAnalysisWindow; index < orderedPrices.Count - horizonTradingDays; index++)
                {
                    var window = orderedPrices
                        .Take(index + 1)
                        .ToList();

                    int score;
                    SignalRecommendation recommendation;

                    if (horizonTradingDays <= 3)
                    {
                        var shortScored = ShortHorizonScoreEngine.Evaluate(window);
                        score = shortScored.Score;
                        recommendation = shortScored.Recommendation;
                    }
                    else
                    {
                        var scored = TechnicalScoreEngine.Evaluate(window);
                        score = scored.Score;
                        recommendation = scored.Recommendation;
                    }

                    if (score < minimumScore ||
                        recommendation is not (SignalRecommendation.Buy or SignalRecommendation.StrongBuy))
                    {
                        continue;
                    }

                    // Sinyal kapanıştan sonra bilinir; giriş izleyen işlem günü açılışından yapılır.
                    var signal = orderedPrices[index];
                    var entry = orderedPrices[index + 1];
                    var exit = orderedPrices[index + horizonTradingDays];
                    var entryPrice = entry.Open > 0 ? entry.Open : entry.Close;
                    var grossReturnPercent = entryPrice == 0
                        ? 0
                        : ((exit.Close - entryPrice) / entryPrice) * 100;
                    var returnPercent = grossReturnPercent - RoundTripCostPercent;

                    localTrades.Add(new BacktestTradeResult
                    {
                        Symbol = stock.Symbol,
                        Name = stock.Name,
                        Sector = stock.Sector,
                        SignalDate = signal.Date,
                        EntryDate = entry.Date,
                        ExitDate = exit.Date,
                        EntryPrice = Math.Round(entryPrice, 2),
                        ExitPrice = Math.Round(exit.Close, 2),
                        ReturnPercent = Math.Round(returnPercent, 2),
                        GrossReturnPercent = Math.Round(grossReturnPercent, 2),
                        Score = score,
                        Recommendation = recommendation
                    });

                    index += horizonTradingDays - 1;
                }

                return (IReadOnlyList<BacktestTradeResult>)localTrades;
            }
            catch
            {
                return (IReadOnlyList<BacktestTradeResult>)Array.Empty<BacktestTradeResult>();
            }
            finally
            {
                concurrency.Release();
            }
        });

        var tradeBatches = await Task.WhenAll(stockTasks);
        trades.AddRange(tradeBatches.SelectMany(x => x));

        var symbolSummaries = trades
            .GroupBy(x => new { x.Symbol, x.Name, x.Sector })
            .Select(x => new BacktestSymbolSummary
            {
                Symbol = x.Key.Symbol,
                Name = x.Key.Name,
                Sector = x.Key.Sector,
                SignalCount = x.Count(),
                SuccessRatePercent = Math.Round((decimal)x.Count(y => y.IsSuccessful) / x.Count() * 100, 2),
                AverageReturnPercent = Math.Round(x.Average(y => y.ReturnPercent), 2),
                BestReturnPercent = Math.Round(x.Max(y => y.ReturnPercent), 2)
            })
            .OrderByDescending(x => x.SuccessRatePercent)
            .ThenByDescending(x => x.AverageReturnPercent)
            .Take(15)
            .ToList();

        return new BacktestDashboard
        {
            HorizonTradingDays = horizonTradingDays,
            MinimumScore = minimumScore,
            OnlyParticipationCompliant = onlyParticipationCompliant,
            TotalSignals = trades.Count,
            SuccessfulSignals = trades.Count(x => x.IsSuccessful),
            SuccessRatePercent = trades.Count == 0
                ? 0
                : Math.Round((decimal)trades.Count(x => x.IsSuccessful) / trades.Count * 100, 2),
            AverageReturnPercent = trades.Count == 0 ? 0 : Math.Round(trades.Average(x => x.ReturnPercent), 2),
            BestReturnPercent = trades.Count == 0 ? 0 : Math.Round(trades.Max(x => x.ReturnPercent), 2),
            WorstReturnPercent = trades.Count == 0 ? 0 : Math.Round(trades.Min(x => x.ReturnPercent), 2),
            RoundTripCostPercent = RoundTripCostPercent,
            RecentSignals = trades
                .OrderByDescending(x => x.SignalDate)
                .ThenByDescending(x => x.Score)
                .Take(30)
                .ToList(),
            SymbolSummaries = symbolSummaries
        };
    }
}
