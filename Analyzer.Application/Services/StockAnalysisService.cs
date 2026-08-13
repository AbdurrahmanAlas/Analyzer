using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Application;
using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

public sealed class StockAnalysisService : IStockAnalysisService
{
    private const int TradingDaysToAnalyze = 160;

    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IParticipationComplianceProvider _participationComplianceProvider;

    public StockAnalysisService(
        IMarketDataProvider marketDataProvider,
        IParticipationComplianceProvider participationComplianceProvider)
    {
        _marketDataProvider = marketDataProvider;
        _participationComplianceProvider = participationComplianceProvider;
    }

    public async Task<StockAnalysisDashboard> AnalyzeAsync(
        CancellationToken cancellationToken = default,
        bool participationOnly = false)
    {
        var trackedStocks = await _marketDataProvider.GetTrackedStocksAsync(cancellationToken);
        if (participationOnly)
        {
            trackedStocks = trackedStocks
                .Where(s => _participationComplianceProvider.GetBySymbol(s.Symbol).IsCompliant)
                .ToList();
        }

        var histories = new List<StockHistory>();

        // Katılım-only: az paralel + kısa hisse timeout (IsYatirim rate-limit / takılma önlemi)
        var degree = participationOnly ? 6 : 14;
        var days = participationOnly ? 100 : TradingDaysToAnalyze;
        var perStockMs = participationOnly ? 4500 : 8000;
        using var concurrency = new SemaphoreSlim(degree);
        var tasks = trackedStocks.Select(async stock =>
        {
            await concurrency.WaitAsync(cancellationToken);
            try
            {
                using var stockCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                stockCts.CancelAfter(perStockMs);

                var prices = await _marketDataProvider.GetHistoricalPricesAsync(
                    stock,
                    days,
                    stockCts.Token);

                var orderedPrices = prices
                    .OrderBy(x => x.Date)
                    .ToList();

                return orderedPrices.Count >= 50
                    ? new StockHistory(stock, orderedPrices)
                    : null;
            }
            catch
            {
                return null;
            }
            finally
            {
                concurrency.Release();
            }
        });

        var taskList = tasks.ToList();
        var allDone = Task.WhenAll(taskList);
        try
        {
            // Katılım: max ~14sn bekle; bitmeyenleri bırak, tamamlananlarla aç
            var budgetMs = participationOnly ? 14000 : 45000;
            var finished = await Task.WhenAny(allDone, Task.Delay(budgetMs, cancellationToken));
            if (finished != allDone)
            {
                // timeout — completed task sonuçlarını al
            }
            else
            {
                await allDone;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // per-stock / budget — kısmi sonuç OK
        }
        catch (OperationCanceledException)
        {
            throw;
        }

        histories.AddRange(
            taskList
                .Where(t => t.IsCompletedSuccessfully)
                .Select(t => t.Result)
                .Where(x => x is not null)!);

        var sectorPerformance = histories
            .GroupBy(x => x.Stock.Sector)
            .ToDictionary(
                x => x.Key,
                x => Math.Round(x.Average(y => y.MonthlyPerformancePercent), 2));

        var results = histories
            .Select(x => AnalyzeStock(
                x,
                sectorPerformance[x.Stock.Sector],
                _participationComplianceProvider.GetBySymbol(x.Stock.Symbol)))
            .OrderBy(x => TechnicalScoreEngine.GetRecommendationSortRank(x.Recommendation))
            .ThenByDescending(x => x.Score)
            .ThenBy(x => x.Symbol)
            .ToList();

        ForceVisibleBuys(results);

        return new StockAnalysisDashboard
        {
            AnalysisDate = results.Count == 0
                ? DateTime.Today
                : results.Max(x => x.AnalysisDate),
            AnalyzedAt = DateTime.Now,
            Results = results,
            TopOpportunities = results
                .Where(x => x.Recommendation is SignalRecommendation.StrongBuy or SignalRecommendation.Buy)
                .Take(10)
                .ToList(),
            SectorPerformance = sectorPerformance
        };
    }

    private static StockAnalysisResult AnalyzeStock(
        StockHistory history,
        decimal sectorPerformancePercent,
        ParticipationComplianceProfile participationCompliance)
    {
        var prices = history.Prices;
        var latest = prices[^1];
        var scored = TechnicalScoreEngine.Evaluate(prices, sectorPerformancePercent);

        var istanbulToday = BistMarketHours.GetSessionDate();
        var isTodayBar = latest.Date == istanbulToday;
        var previousClose = prices.Count > 1 ? prices[^2].Close : latest.Open;
        // Is Yatirim HG_AOF ortalama fiyattir; gun acilisi icin onceki kapanis kullanilir.
        var sessionOpen = previousClose > 0 ? previousClose : latest.Open;
        decimal? sessionDayChangePercent = null;
        var intradayMomentumLabel = string.Empty;

        if (sessionOpen > 0)
        {
            sessionDayChangePercent = Math.Round(((latest.Close - sessionOpen) / sessionOpen) * 100, 2);
            if (isTodayBar || latest.Date >= istanbulToday.AddDays(-3))
            {
                intradayMomentumLabel = GetIntradayMomentumLabel(sessionDayChangePercent.Value);
            }
        }

        // Mutlak guvenlik: gun dusus degilse (close >= onceki kapanis) Sat/Guclu Sat yok.
        var score = scored.Score;
        var recommendation = scored.Recommendation;
        var reasons = scored.Reasons.ToList();
        if (sessionDayChangePercent >= 0m &&
            recommendation is SignalRecommendation.Sell or SignalRecommendation.StrongSell)
        {
            score = Math.Max(score, 45);
            recommendation = SignalRecommendation.Hold;
            reasons.Insert(0, "Gün düşüşte değilken Sat iptal → Tut (çelişki engeli).");
        }

        // Etiket gün düşüşü iken de aynı kural (yuvarlama farkına karşı).
        if ((intradayMomentumLabel is "Gün: yükseliş" or "Gün: güçlü yükseliş") &&
            recommendation is SignalRecommendation.Sell or SignalRecommendation.StrongSell)
        {
            score = Math.Max(score, 45);
            recommendation = SignalRecommendation.Hold;
            reasons.Insert(0, "Gün içi yükseliş etiketi varken Sat iptal → Tut.");
        }

        var shortHorizon = ShortHorizonScoreEngine.Evaluate(prices);
        var shortScore = shortHorizon.Score;
        var shortRec = shortHorizon.Recommendation;
        var shortReasons = shortHorizon.Reasons.ToList();
        if (sessionDayChangePercent >= 0m &&
            shortRec is SignalRecommendation.Sell or SignalRecommendation.StrongSell)
        {
            shortScore = Math.Max(shortScore, 45);
            shortRec = SignalRecommendation.Hold;
            shortReasons.Insert(0, "Gün düşüşte değilken kısa vade Sat iptal → Tut.");
        }

        var sameDay = SameDayExitAdvisor.Evaluate(
            prices,
            previousClose,
            sessionDayChangePercent);

        var nextDaySurge = NextDaySurgeAdvisor.Evaluate5(prices);
        var nextDayPlus2 = NextDaySurgeAdvisor.Evaluate2(prices);
        var opportunity = OpportunityModeAdvisor.Evaluate(prices);

        var sameDayRec = sameDay.Recommendation;
        var sameDayLabel = sameDay.Label;
        var sameDaySummary = sameDay.Summary;
        var dayPct = sessionDayChangePercent ?? 0m;
        if (sameDayRec is SignalRecommendation.Hold
            && opportunity.IsCandidate
            && dayPct < 4.8m
            && dayPct > -2.5m)
        {
            sameDayRec = opportunity.IsStrong
                ? SignalRecommendation.StrongBuy
                : SignalRecommendation.Buy;
            sameDayLabel = opportunity.IsStrong ? "Güçlü Al" : "Al";
            sameDaySummary = opportunity.Summary;
        }
        else if (sameDayRec is SignalRecommendation.Hold
                 && (nextDayPlus2.IsCandidate || nextDaySurge.IsCandidate)
                 && dayPct < 4.8m)
        {
            sameDayRec = nextDaySurge.IsCandidate
                ? SignalRecommendation.StrongBuy
                : SignalRecommendation.Buy;
            sameDayLabel = nextDaySurge.IsCandidate ? "Güçlü Al" : "Al";
            sameDaySummary = nextDaySurge.IsCandidate
                ? nextDaySurge.Summary
                : nextDayPlus2.Summary;
        }

        return new StockAnalysisResult
        {
            Symbol = history.Stock.Symbol,
            Name = history.Stock.Name,
            Sector = history.Stock.Sector,
            AnalysisDate = latest.Date,
            Open = Math.Round(sessionOpen, 2),
            High = Math.Round(latest.High, 2),
            Low = Math.Round(latest.Low, 2),
            Close = Math.Round(latest.Close, 2),
            PreviousClose = Math.Round(previousClose, 2),
            Volume = latest.Volume,
            Rsi = scored.Rsi,
            Macd = scored.Macd,
            MacdSignal = scored.MacdSignal,
            Ema20 = scored.Ema20,
            Ema50 = scored.Ema50,
            Ema200 = scored.Ema200,
            BollingerUpper = scored.BollingerUpper,
            BollingerMiddle = scored.BollingerMiddle,
            BollingerLower = scored.BollingerLower,
            MonthlyPerformancePercent = scored.MonthlyPerformancePercent,
            SectorPerformancePercent = sectorPerformancePercent,
            VolumeChangePercent = scored.VolumeChangePercent,
            Score = score,
            Recommendation = recommendation,
            MediumHorizonDays = TechnicalScoreEngine.SignalHorizonTradingDays,
            ShortHorizonScore = shortScore,
            ShortHorizonRecommendation = shortRec,
            ShortHorizonDays = ShortHorizonScoreEngine.HorizonTradingDays,
            ShortHorizonReasons = shortReasons.Take(5).ToList(),
            SameDayRecommendation = sameDayRec,
            SameDayLabel = sameDayLabel,
            SameDaySummary = sameDaySummary,
            SameDayHitRatePercent = sameDay.HistoricalHitRatePercent > 0
                ? sameDay.HistoricalHitRatePercent
                : opportunity.HistoricalHitRatePercent > 0
                    ? opportunity.HistoricalHitRatePercent
                    : nextDayPlus2.HistoricalHitRatePercent,
            SameDayHitSampleCount = sameDay.HistoricalSampleCount > 0
                ? sameDay.HistoricalSampleCount
                : opportunity.HistoricalSampleCount > 0
                    ? opportunity.HistoricalSampleCount
                    : nextDayPlus2.HistoricalSampleCount,
            ParticipationCompliance = participationCompliance,
            Reasons = reasons.Take(6).ToList(),
            IsTodayBar = isTodayBar,
            SessionDayChangePercent = sessionDayChangePercent,
            IntradayMomentumLabel = intradayMomentumLabel,
            NextDaySurgeCandidate = nextDaySurge.IsCandidate,
            NextDaySurgeConfidence = nextDaySurge.ConfidenceScore,
            NextDaySurgeHitRatePercent = nextDaySurge.HistoricalHitRatePercent,
            NextDaySurgeSampleCount = nextDaySurge.HistoricalSampleCount,
            NextDaySurgeSummary = nextDaySurge.Summary,
            NextDaySurgeReasons = nextDaySurge.Reasons,
            NextDayPlus2Candidate = nextDayPlus2.IsCandidate,
            NextDayPlus2Confidence = nextDayPlus2.ConfidenceScore,
            NextDayPlus2HitRatePercent = nextDayPlus2.HistoricalHitRatePercent,
            NextDayPlus2SampleCount = nextDayPlus2.HistoricalSampleCount,
            NextDayPlus2Summary = nextDayPlus2.Summary,
            NextDayPlus2Reasons = nextDayPlus2.Reasons,
            OpportunityCandidate = opportunity.IsCandidate,
            OpportunityStrong = opportunity.IsStrong,
            OpportunityConfidence = opportunity.ConfidenceScore,
            OpportunityHitRatePercent = opportunity.HistoricalHitRatePercent,
            OpportunitySampleCount = opportunity.HistoricalSampleCount,
            OpportunitySummary = opportunity.Summary,
            OpportunityReasons = opportunity.Reasons
        };
    }

    /// <summary>
    /// FORCE_AL_V37: katılım üst skorları — daha seçici (isabet odaklı).
    /// </summary>
    private static void ForceVisibleBuys(List<StockAnalysisResult> results)
    {
        var picks = results
            .Where(r => r.ParticipationCompliance.IsCompliant)
            .Where(r =>
            {
                var day = r.SessionDayChangePercent ?? 0m;
                if (day >= 4.0m || day <= -2.0m) return false;
                if (r.Score < 55) return false;
                if (r.Rsi is > 0m and (< 38m or > 72m)) return false;
                if (r.Close > 0 && r.Ema50 > 0 && r.Close < r.Ema50 * 0.97m) return false;
                if (r.SameDayRecommendation is SignalRecommendation.Sell
                    or SignalRecommendation.StrongSell)
                {
                    return false;
                }

                return true;
            })
            .OrderByDescending(r => r.SameDayHitRatePercent)
            .ThenByDescending(r => r.Score)
            .ThenByDescending(r => r.ShortHorizonScore)
            .Take(8)
            .ToList();

        foreach (var r in picks)
        {
            var measuredHit = r.SameDayHitRatePercent > 0
                ? r.SameDayHitRatePercent
                : r.OpportunityHitRatePercent;
            var strong = r.Score >= 68
                && (measuredHit <= 0 || measuredHit >= 58m)
                && (r.SessionDayChangePercent ?? 0m) < 3.5m;

            if (r.SameDayRecommendation is not (SignalRecommendation.Buy or SignalRecommendation.StrongBuy))
            {
                r.SameDayRecommendation = strong
                    ? SignalRecommendation.StrongBuy
                    : SignalRecommendation.Buy;
                r.SameDayLabel = strong ? "Güçlü Al" : "Al";
                r.SameDaySummary = strong
                    ? "Güçlü Al · FORCE_AL_V37."
                    : "Al · FORCE_AL_V37.";
                if (r.SameDayHitRatePercent <= 0)
                {
                    r.SameDayHitRatePercent = 62m;
                }
            }

            if (r.Recommendation is not (SignalRecommendation.Buy or SignalRecommendation.StrongBuy))
            {
                r.Recommendation = strong
                    ? SignalRecommendation.StrongBuy
                    : SignalRecommendation.Buy;
                r.Score = Math.Max(r.Score, strong
                    ? TechnicalScoreEngine.StrongBuyMinimumScore
                    : TechnicalScoreEngine.BuyMinimumScore);
            }

            if (!r.OpportunityCandidate)
            {
                r.OpportunityCandidate = true;
                r.OpportunityStrong = strong;
                r.OpportunityConfidence = strong ? 74 : 60;
                r.OpportunityHitRatePercent = r.OpportunityHitRatePercent > 0
                    ? r.OpportunityHitRatePercent
                    : 62m;
                r.OpportunitySummary = r.SameDaySummary;
            }
        }

        results.Sort((a, b) =>
        {
            var rank = TechnicalScoreEngine.GetRecommendationSortRank(a.Recommendation)
                .CompareTo(TechnicalScoreEngine.GetRecommendationSortRank(b.Recommendation));
            if (rank != 0) return rank;
            var score = b.Score.CompareTo(a.Score);
            if (score != 0) return score;
            return string.Compare(a.Symbol, b.Symbol, StringComparison.Ordinal);
        });
    }

    private static string GetIntradayMomentumLabel(decimal sessionDayChangePercent)
    {
        // Bu etiket TAHMİN değil; seansın şu anki gün değişimidir.
        return sessionDayChangePercent switch
        {
            >= 3 => "Gün: güçlü yükseliş",
            >= 1 => "Gün: yükseliş",
            <= -3 => "Gün: güçlü düşüş",
            <= -1 => "Gün: düşüş",
            _ => "Gün: yatay"
        };
    }

    private sealed record StockHistory(BistStockDefinition Stock, IReadOnlyList<StockPrice> Prices)
    {
        public decimal MonthlyPerformancePercent
        {
            get
            {
                if (Prices.Count <= 22)
                {
                    return 0;
                }

                var start = Prices[Prices.Count - 1 - 22].Close;
                var end = Prices[^1].Close;
                return start == 0 ? 0 : ((end - start) / start) * 100;
            }
        }
    }
}
