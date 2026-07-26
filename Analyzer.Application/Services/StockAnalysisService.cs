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

    public async Task<StockAnalysisDashboard> AnalyzeAsync(CancellationToken cancellationToken = default)
    {
        var trackedStocks = await _marketDataProvider.GetTrackedStocksAsync(cancellationToken);
        var histories = new List<StockHistory>();

        // 28 paralel istek: ~80 hisseyi birkaç turda bitirir.
        using var concurrency = new SemaphoreSlim(28);
        var tasks = trackedStocks.Select(async stock =>
        {
            await concurrency.WaitAsync(cancellationToken);
            try
            {
                var prices = await _marketDataProvider.GetHistoricalPricesAsync(
                    stock,
                    TradingDaysToAnalyze,
                    cancellationToken);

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

        var fetched = await Task.WhenAll(tasks);
        histories.AddRange(fetched.Where(x => x is not null)!);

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
            SameDayRecommendation = sameDay.Recommendation,
            SameDayLabel = sameDay.Label,
            SameDaySummary = sameDay.Summary,
            SameDayHitRatePercent = sameDay.HistoricalHitRatePercent,
            SameDayHitSampleCount = sameDay.HistoricalSampleCount,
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
            NextDayPlus2Reasons = nextDayPlus2.Reasons
        };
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
