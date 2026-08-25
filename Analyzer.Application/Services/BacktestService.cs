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
        var calibrationSamples = new List<BacktestSignalSample>();
        using var concurrency = new SemaphoreSlim(8);

        var stockTasks = stocks.Select(async (BistStockDefinition stock) =>
        {
            if (onlyParticipationCompliant &&
                !_participationComplianceProvider.GetBySymbol(stock.Symbol).IsCompliant)
            {
                return ((IReadOnlyList<BacktestTradeResult>)Array.Empty<BacktestTradeResult>(),
                    (IReadOnlyList<BacktestSignalSample>)Array.Empty<BacktestSignalSample>());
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
                var localSamples = new List<BacktestSignalSample>();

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

                    // Sinyal kapanıştan sonra bilinir; giriş izleyen işlem günü açılışından yapılır.
                    var signal = orderedPrices[index];
                    var entry = orderedPrices[index + 1];
                    var exit = orderedPrices[index + horizonTradingDays];
                    var entryPrice = entry.Open > 0 ? entry.Open : entry.Close;
                    var grossReturnPercent = entryPrice == 0
                        ? 0
                        : ((exit.Close - entryPrice) / entryPrice) * 100;
                    var returnPercent = grossReturnPercent - RoundTripCostPercent;

                    localSamples.Add(new BacktestSignalSample(
                        score,
                        recommendation,
                        Math.Round(returnPercent, 2),
                        Math.Round(grossReturnPercent, 2)));

                    if (score < minimumScore ||
                        recommendation is not (SignalRecommendation.Buy or SignalRecommendation.StrongBuy))
                    {
                        continue;
                    }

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

                return ((IReadOnlyList<BacktestTradeResult>)localTrades, (IReadOnlyList<BacktestSignalSample>)localSamples);
            }
            catch
            {
                return ((IReadOnlyList<BacktestTradeResult>)Array.Empty<BacktestTradeResult>(),
                    (IReadOnlyList<BacktestSignalSample>)Array.Empty<BacktestSignalSample>());
            }
            finally
            {
                concurrency.Release();
            }
        });

        var tradeBatches = await Task.WhenAll(stockTasks);
        trades.AddRange(tradeBatches.SelectMany(x => x.Item1));
        calibrationSamples.AddRange(tradeBatches.SelectMany(x => x.Item2));

        var calibration = BuildCalibrationSummary(calibrationSamples, minimumScore);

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
            Calibration = calibration,
            RecentSignals = trades
                .OrderByDescending(x => x.SignalDate)
                .ThenByDescending(x => x.Score)
                .Take(30)
                .ToList(),
            SymbolSummaries = symbolSummaries
        };
    }

    private static BacktestCalibrationSummary BuildCalibrationSummary(
        IReadOnlyList<BacktestSignalSample> samples,
        int currentMinimumScore)
    {
        if (samples.Count == 0)
        {
            return new BacktestCalibrationSummary
            {
                SampleCount = 0,
                RecommendedMinimumScore = currentMinimumScore,
                Reason = "Kalibrasyon için yeterli örnek yok."
            };
        }

        var thresholdRows = new List<BacktestThresholdSnapshot>();
        for (var threshold = 65; threshold <= 90; threshold++)
        {
            var selected = samples.Where(x => x.Score >= threshold).ToList();
            if (selected.Count == 0)
            {
                continue;
            }

            thresholdRows.Add(new BacktestThresholdSnapshot
            {
                MinimumScore = threshold,
                CandidateCount = selected.Count,
                SuccessRatePercent = Math.Round((decimal)selected.Count(x => x.ReturnPercent > 0) / selected.Count * 100m, 2),
                AverageReturnPercent = Math.Round(selected.Average(x => x.ReturnPercent), 2)
            });
        }

        var bestSuccessRate = thresholdRows.Count == 0
            ? 0m
            : thresholdRows.Max(x => x.SuccessRatePercent);

        var bestAverageReturn = thresholdRows.Count == 0
            ? 0m
            : thresholdRows.Max(x => x.AverageReturnPercent);

        if (thresholdRows.Count == 0)
        {
            return new BacktestCalibrationSummary
            {
                SampleCount = samples.Count,
                RecommendedMinimumScore = currentMinimumScore,
                Reason = "Kalibrasyon için 65+ skor eşiğini geçen örnek bulunamadı."
            };
        }

        var stableCandidates = thresholdRows
            .Where(x => x.CandidateCount >= 20)
            .Where(x => x.SuccessRatePercent >= bestSuccessRate - 2.5m)
            .Where(x => x.AverageReturnPercent >= -0.1m)
            .OrderByDescending(x => x.CandidateCount)
            .ThenByDescending(x => x.AverageReturnPercent)
            .ThenByDescending(x => x.SuccessRatePercent)
            .ToList();

        var recommended = stableCandidates.FirstOrDefault()
            ?? thresholdRows
                .Where(x => x.CandidateCount >= 10)
                .OrderByDescending(x => x.SuccessRatePercent)
                .ThenByDescending(x => x.AverageReturnPercent)
                .ThenByDescending(x => x.CandidateCount)
                .FirstOrDefault()
            ?? thresholdRows.OrderByDescending(x => x.SuccessRatePercent).First();

        var reason = recommended.MinimumScore < currentMinimumScore
            ? $"Geçmiş backtest daha geniş bir havuz öneriyor: {recommended.MinimumScore} skoru, daha fazla aday üretirken kaliteyi büyük ölçüde koruyor."
            : $"Geçmiş backtest mevcut eşiği doğruluyor: {recommended.MinimumScore} skoru, başarı/aday dengesinde en uygun noktaya yakın görünüyor.";

        return new BacktestCalibrationSummary
        {
            SampleCount = samples.Count,
            RecommendedMinimumScore = recommended.MinimumScore,
            RecommendedCandidateCount = recommended.CandidateCount,
            RecommendedSuccessRatePercent = recommended.SuccessRatePercent,
            RecommendedAverageReturnPercent = recommended.AverageReturnPercent,
            BestSuccessRatePercent = bestSuccessRate,
            BestAverageReturnPercent = bestAverageReturn,
            Reason = reason,
            Thresholds = thresholdRows
                .OrderByDescending(x => x.SuccessRatePercent)
                .ThenByDescending(x => x.AverageReturnPercent)
                .ThenByDescending(x => x.CandidateCount)
                .Take(5)
                .ToList()
        };
    }

    private sealed record BacktestSignalSample(
        int Score,
        SignalRecommendation Recommendation,
        decimal ReturnPercent,
        decimal GrossReturnPercent);
}
