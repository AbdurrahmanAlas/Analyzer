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
        bool participationOnly = false,
        DateTime? asOfDate = null)
    {
        var trackedStocks = await _marketDataProvider.GetTrackedStocksAsync(cancellationToken);
        if (participationOnly)
        {
            trackedStocks = trackedStocks
                .Where(s => _participationComplianceProvider.GetBySymbol(s.Symbol).IsCompliant)
                .ToList();
        }

        var asOf = asOfDate?.Date;
        var histories = new List<(StockHistory History, StockPrice? NextBar)>();

        var degree = participationOnly ? 10 : 14;
        var days = participationOnly ? 100 : TradingDaysToAnalyze;
        var perStockMs = participationOnly ? 7000 : 8000;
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

                StockPrice? nextBar = null;
                if (asOf.HasValue)
                {
                    nextBar = orderedPrices.FirstOrDefault(p => p.Date.Date > asOf.Value);
                    orderedPrices = orderedPrices
                        .Where(p => p.Date.Date <= asOf.Value)
                        .ToList();
                }

                if (orderedPrices.Count < 50)
                {
                    return ((StockHistory History, StockPrice? NextBar)?)null;
                }

                return (new StockHistory(stock, orderedPrices), nextBar);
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
            var budgetMs = participationOnly ? 52000 : 50000;
            var finished = await Task.WhenAny(allDone, Task.Delay(budgetMs));
            if (finished == allDone)
            {
                try { await allDone; } catch { /* kısmi */ }
            }
        }
        catch (OperationCanceledException)
        {
        }

        histories.AddRange(
            taskList
                .Where(t => t.IsCompletedSuccessfully && t.Result is not null)
                .Select(t => t.Result!.Value));

        var sectorPerformance = histories
            .GroupBy(x => x.History.Stock.Sector)
            .ToDictionary(
                x => x.Key,
                x => Math.Round(x.Average(y => y.History.MonthlyPerformancePercent), 2));

        var results = histories
            .Select(x =>
            {
                var result = AnalyzeStock(
                    x.History,
                    sectorPerformance[x.History.Stock.Sector],
                    _participationComplianceProvider.GetBySymbol(x.History.Stock.Symbol));

                if (asOf.HasValue)
                {
                    var outcome = PredictionOutcomeEvaluator.Evaluate(
                        result.SameDayRecommendation,
                        result.Close,
                        x.NextBar);
                    result.PredictionOutcome = outcome.Code;
                    result.PredictionOutcomeText = outcome.Text;
                    result.OutcomeReturnPercent = outcome.NextDayReturnPercent;
                    result.OutcomeTradeReturnPercent = outcome.TradableReturnPercent;
                }
                else
                {
                    result.PredictionOutcome = "pending";
                    result.PredictionOutcomeText = "Canlı · sonuç sonra";
                }

                return result;
            })
            .OrderBy(x => TechnicalScoreEngine.GetRecommendationSortRank(x.SameDayRecommendation))
            .ThenByDescending(x => x.Score)
            .ThenBy(x => x.Symbol)
            .ToList();

        ForceVisibleBuys(results);

        return new StockAnalysisDashboard
        {
            AnalysisDate = results.Count == 0
                ? (asOf ?? DateTime.Today)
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
        var nextDayTenPercent = NextDaySurgeAdvisor.Evaluate10(prices);
        var nextDayPlus2 = NextDaySurgeAdvisor.Evaluate2(prices);
        var opportunity = OpportunityModeAdvisor.Evaluate(prices);

        var sameDayRec = sameDay.Recommendation;
        var sameDayLabel = sameDay.Label;
        var sameDaySummary = sameDay.Summary;

        ApplyGreenDayOpportunity(
            ref sameDayRec,
            ref sameDayLabel,
            ref sameDaySummary,
            opportunity,
            sessionDayChangePercent,
            participationCompliance.IsCompliant);

        var profitChain = ProfitChainAdvisor.Evaluate(
            prices,
            previousClose,
            sessionDayChangePercent,
            isTodayBar);
        ApplyProfitChainSell(ref sameDayRec, ref sameDayLabel, ref sameDaySummary, profitChain);

        // QUALITY_V46: aynı gün sinyalini fırsat/surge ile şişirme — sadece SameDayExitAdvisor + yeşil gün fırsat.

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
            AverageVolume20 = (long)Math.Round(prices.TakeLast(Math.Min(20, prices.Count)).Average(x => (decimal)x.Volume)),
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
            NextDayTenPercentCandidate = nextDayTenPercent.IsCandidate,
            NextDayTenPercentConfidence = nextDayTenPercent.ConfidenceScore,
            NextDayTenPercentHitRatePercent = nextDayTenPercent.HistoricalHitRatePercent,
            NextDayTenPercentSampleCount = nextDayTenPercent.HistoricalSampleCount,
            NextDayTenPercentSummary = nextDayTenPercent.Summary,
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
            OpportunityReasons = opportunity.Reasons,
            ProfitChainZone = profitChain.Zone,
            ProfitChainLabel = profitChain.Label,
            ProfitChainSummary = profitChain.Summary,
            ProfitChainTypicalPeakPercent = profitChain.TypicalPeakPercent,
            ProfitChainFadeAfterPeakPercent = profitChain.FadeAfterPeakPercent,
            ProfitChainSampleCount = profitChain.SampleCount,
            ProfitChainSuggestSell = profitChain.SuggestSell
        };
    }

    /// <summary>
    /// QUALITY_V50: sahte Al üretme. Güçlü kapanış yolunu düşürme; sadece zayıf peşinden koşmayı kes.
    /// </summary>
    private static void ForceVisibleBuys(List<StockAnalysisResult> results)
    {
        foreach (var r in results)
        {
            var day = r.SessionDayChangePercent ?? 0m;
            var preMarket = !BistMarketHours.IsSessionOpen();
            var isStrongClose = r.SameDaySummary.Contains("Güçlü kapanış", StringComparison.OrdinalIgnoreCase);
            var isGreenDayOpportunity = r.SameDaySummary.Contains("Yeşil gün fırsat", StringComparison.OrdinalIgnoreCase);
            var chaseLimit = isGreenDayOpportunity
                ? SameDayExitAdvisor.MaxChaseDayPercentOpportunity
                : SameDayExitAdvisor.MaxChaseDayPercent;

            if (r.SameDayRecommendation is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
            {
                var evidence = ValidatedSignalGate.Evaluate(
                    r.SameDayHitRatePercent,
                    r.SameDayHitSampleCount);
                if (!evidence.IsVerified)
                {
                    r.SameDayRecommendation = SignalRecommendation.Hold;
                    r.SameDayLabel = "Bekle";
                    r.SameDaySummary = $"Aynı gün Al iptal · {evidence.Summary}";
                }
            }

            // Günlük kesin Al eşiği çok seçicidir. Teknik şartları eksiksiz
            // geçen ancak geçmiş örneği yetersiz hisseler "Teyitli Al" olarak
            // ayrı gösterilir; doğrudan Al değildir ve saatinde tekrar teyit
            // gerektirir. Böylece ekran boş kalmadan güven seviyesi saklanmaz.
            if (r.SameDayRecommendation == SignalRecommendation.Hold &&
                IsTacticalIntradayCandidate(r))
            {
                r.SameDayRecommendation = SignalRecommendation.Buy;
                var beforeConfirmationTime = BistMarketHours.IsSessionOpen()
                    && BistMarketHours.GetIstanbulNow().TimeOfDay < new TimeSpan(14, 0, 0);
                r.SameDayLabel = beforeConfirmationTime ? "Teyit Bekle" : "Teyitli Al";
                r.SameDaySummary = beforeConfirmationTime
                    ? "14:00 teyidi bekleniyor; bu henüz Al emri değildir. Fiyat/hacim olumlu kalmazsa plan iptal."
                    : "Teknik kurulum olumlu; geçmiş doğrulama yetersiz. 14:00 teyit olmadan alma.";
            }

            // Riskli Al varsayılan listeye girmez. Bu, daha fazla aday görmek
            // isteyen kullanıcı için daha düşük teknik eşikli ayrı bir görünüm;
            // geçmiş başarı kanıtı olmadığı için "Al" kararı sayılmaz.
            if (r.SameDayRecommendation == SignalRecommendation.Hold &&
                IsRiskyIntradayCandidate(r))
            {
                r.RiskyBuyCandidate = true;
                r.RiskyBuyLabel = "Kapanış +%2 adayı";
                r.RiskyBuySummary =
                    "Kapanışta +%2 hareket için erken teknik aday. Kesin Al değildir; 12:15 fiyat/hacim teyidi bozulursa alma.";
            }

            if (r.SameDayRecommendation == SignalRecommendation.Hold &&
                !r.RiskyBuyCandidate && IsOnePercentIntradayCandidate(r))
            {
                r.RiskyBuyCandidate = true;
                r.RiskyBuyLabel = "Kapanış +%1 adayı";
                r.RiskyBuySummary =
                    "Kapanışta +%1 hareket için teknik aday. Kesin Al değildir; fiyat/hacim tersine dönerse alma.";
            }

            // Seans açılmadan canlı fiyat/hacim oluşmadığı için son kesin kapanışın
            // RSI, MACD, EMA trendi, hacim değişimi ve kısa vade skorunu birlikte
            // kullan. Bu satır Al emri değil; açılışta yeniden teyit edilir.
            if (preMarket && r.SameDayRecommendation == SignalRecommendation.Hold &&
                !r.RiskyBuyCandidate && IsPreMarketPlus2Candidate(r))
            {
                r.RiskyBuyCandidate = true;
                r.RiskyBuyLabel = "Piyasa öncesi +%2 adayı";
                r.RiskyBuySummary =
                    "Dünkü kesin kapanıştaki RSI/MACD, EMA trendi, hacim ve kısa vade skoru olumlu. 10:00 açılış fiyatı tersine dönerse alma.";
            }

            // Büyük günleri erken yakalamak için fiyat + hacim temposunu ayrı
            // takip et. Bu etiket, %10 hedefi ya da kesin Al değildir; normal
            // Al eşiğini düşürmeden izleme/riskli görünümde yer alır.
            var radar = EarlyMomentumRadar.Evaluate(r);
            var preMarketSurge = preMarket && IsPreMarketSurgeCandidate(r);
            r.TenPercentRadarCandidate = r.NextDayTenPercentCandidate || (r.SameDayRecommendation is not SignalRecommendation.Sell and not SignalRecommendation.StrongSell
                && (radar.IsCandidate || preMarketSurge));
            r.TenPercentRadarScore = r.TenPercentRadarCandidate
                ? (r.NextDayTenPercentCandidate ? r.NextDayTenPercentConfidence : (radar.IsCandidate ? radar.Score : PreMarketRadarScore(r)))
                : 0;
            r.TenPercentRadarSummary = r.TenPercentRadarCandidate
                ? (r.NextDayTenPercentCandidate
                    ? $"Geçmiş kalibrasyon: {r.NextDayTenPercentSummary} Örnek: {r.NextDayTenPercentSampleCount}, geçmiş isabet %{r.NextDayTenPercentHitRatePercent:N0}. Gelecek için garanti değildir."
                    : preMarketSurge
                    ? "Piyasa öncesi yüksek hareket radarı: dünkü RSI/MACD, EMA trendi, hacim değişimi ve kısa vade skoru birlikte olumlu. Tavan / +%10 olasılığı veya hedefi değildir; açılış sonrası teyit beklenir."
                    : $"{radar.Summary} Bu liste esnek bir momentum radarıdır; işlem öncesi canlı fiyat ve hacim teyidi gerekir.")
                : string.Empty;
            if (r.SameDayRecommendation == SignalRecommendation.Hold &&
                !r.RiskyBuyCandidate && radar.IsCandidate)
            {
                r.RiskyBuyCandidate = true;
                r.RiskyBuyLabel = radar.IsStrong
                    ? "Yüksek hareket radarı"
                    : "Erken hareket radarı";
                r.RiskyBuySummary =
                    $"{radar.Summary} Büyük hareket potansiyeli vardır; %10 tahmini veya garanti değildir.";
            }

            // Zayıf peşinden koşma: gün yükselmiş + güçlü kapanış/fırsat etiketi yok → Bekle
            if (!isStrongClose
                && !isGreenDayOpportunity
                && day >= chaseLimit
                && r.SameDayRecommendation is SignalRecommendation.Buy
                    or SignalRecommendation.StrongBuy)
            {
                r.SameDayRecommendation = SignalRecommendation.Hold;
                r.SameDayLabel = "Bekle";
                r.SameDaySummary =
                    $"Peşinden koşma engeli · gün +%{day:N1} iken Al iptal (QUALITY_V50).";
            }

            if (isGreenDayOpportunity
                && day > SameDayExitAdvisor.MaxChaseDayPercentOpportunity
                && r.SameDayRecommendation is SignalRecommendation.Buy
                    or SignalRecommendation.StrongBuy)
            {
                r.SameDayRecommendation = SignalRecommendation.Hold;
                r.SameDayLabel = "Bekle";
                r.SameDaySummary =
                    $"Fırsat modu üst sınır · gün +%{day:N1} > %{SameDayExitAdvisor.MaxChaseDayPercentOpportunity:N1} → Bekle.";
            }

            // Güçlü kapanış bile +%4.5 üstü uzamışsa alma
            if (isStrongClose
                && day > SameDayExitAdvisor.MaxStrongCloseDayPercent
                && r.SameDayRecommendation is SignalRecommendation.Buy
                    or SignalRecommendation.StrongBuy)
            {
                r.SameDayRecommendation = SignalRecommendation.Hold;
                r.SameDayLabel = "Bekle";
                r.SameDaySummary =
                    $"Aşırı uzama · gün +%{day:N1} > %{SameDayExitAdvisor.MaxStrongCloseDayPercent:N1} → Bekle.";
            }

            if (r.ProfitChainSuggestSell
                && r.SameDayRecommendation is SignalRecommendation.Buy
                    or SignalRecommendation.StrongBuy)
            {
                r.SameDayRecommendation = SignalRecommendation.Sell;
                r.SameDayLabel = "Sat";
                r.SameDaySummary = string.IsNullOrWhiteSpace(r.ProfitChainSummary)
                    ? r.SameDaySummary
                    : r.ProfitChainSummary;
            }

            // Sahte FORCE_AL etiketlerini temizle
            if (r.SameDaySummary.Contains("FORCE_AL", StringComparison.OrdinalIgnoreCase)
                && r.SameDayRecommendation is SignalRecommendation.Buy
                    or SignalRecommendation.StrongBuy)
            {
                r.SameDayRecommendation = SignalRecommendation.Hold;
                r.SameDayLabel = "Bekle";
                r.SameDaySummary = "Eski şişirme Al iptal · QUALITY_V50.";
            }
        }

        results.Sort((a, b) =>
        {
            var rank = TechnicalScoreEngine.GetRecommendationSortRank(a.SameDayRecommendation)
                .CompareTo(TechnicalScoreEngine.GetRecommendationSortRank(b.SameDayRecommendation));
            if (rank != 0) return rank;
            var score = b.Score.CompareTo(a.Score);
            if (score != 0) return score;
            return string.Compare(a.Symbol, b.Symbol, StringComparison.Ordinal);
        });
    }

    private static bool IsTacticalIntradayCandidate(StockAnalysisResult stock)
    {
        var day = stock.SessionDayChangePercent ?? 0m;
        return stock.ParticipationCompliance.IsCompliant
            && stock.Score >= 63
            && stock.ShortHorizonScore >= 58
            && day is >= -0.5m and <= 1.5m
            && stock.Rsi is >= 45m and <= 68m
            && stock.Close > stock.Ema50
            && stock.Close > stock.Ema200
            && stock.Macd >= stock.MacdSignal
            && stock.VolumeChangePercent >= -40m
            && !stock.ProfitChainSuggestSell;
    }

    private static bool IsRiskyIntradayCandidate(StockAnalysisResult stock)
    {
        var day = stock.SessionDayChangePercent ?? 0m;
        var projectedCloseHigh = day + Math.Max(
            0.6m,
            0.8m + (stock.ShortHorizonScore - 47m) / 45m);
        return stock.ParticipationCompliance.IsCompliant
            && stock.Score >= 50
            && stock.ShortHorizonScore >= 47
            && day is >= -1.25m and <= 2.2m
            && stock.Rsi is >= 38m and <= 76m
            && stock.Close >= stock.Ema200 * 0.985m
            // MACD henüz kesişmemiş olabilir; bu nedenle riskli modda
            // zorunlu değil, ama ana Al/Teyitli Al katmanında zorunludur.
            && stock.VolumeChangePercent >= -100m
            // Bu görünüm özellikle +%2 gün sonu senaryosuna yaklaşabilecek
            // adaylar içindir; üst tahmin aralığı bu eşiğe ulaşmıyorsa radar
            // listesinde kalır, +%2 adayına dönüşmez.
            && projectedCloseHigh >= 2m
            && !stock.ProfitChainSuggestSell;
    }

    private static bool IsOnePercentIntradayCandidate(StockAnalysisResult stock)
    {
        var day = stock.SessionDayChangePercent ?? 0m;
        var projectedCloseHigh = day + Math.Max(0.35m, 0.55m + (stock.ShortHorizonScore - 44m) / 55m);
        return stock.ParticipationCompliance.IsCompliant
            && stock.Score >= 52
            && stock.ShortHorizonScore >= 47
            && day is >= -1.5m and <= 1.8m
            && stock.Rsi is >= 40m and <= 74m
            && stock.Close >= stock.Ema200 * 0.98m
            && stock.Macd >= stock.MacdSignal
            && stock.VolumeChangePercent >= -90m
            && projectedCloseHigh >= 1m
            && !stock.ProfitChainSuggestSell;
    }

    private static bool IsPreMarketPlus2Candidate(StockAnalysisResult stock)
    {
        var trendOk =
            stock.Ema50 > 0m &&
            stock.Ema200 > 0m &&
            stock.Close >= stock.Ema50 * 0.99m &&
            stock.Close >= stock.Ema200 * 0.985m;

        var momentumOk =
            stock.Macd >= stock.MacdSignal
            || (stock.Score >= 60 && stock.Rsi is >= 54m and <= 74m);

        return stock.ParticipationCompliance.IsCompliant
            && stock.Score >= 55
            && stock.ShortHorizonScore >= 50
            && stock.Rsi is >= 42m and <= 72m
            && trendOk
            && momentumOk
            && stock.VolumeChangePercent >= -60m
            && !stock.ProfitChainSuggestSell;
    }

    private static bool IsPreMarketSurgeCandidate(StockAnalysisResult stock)
    {
        var trendOk =
            stock.Ema20 > 0m &&
            stock.Ema50 > 0m &&
            stock.Ema200 > 0m &&
            (
                stock.Close >= stock.Ema20 * 0.985m ||
                (stock.Close >= stock.Ema50 * 0.99m && stock.Close >= stock.Ema200 * 0.985m)
            );

        var momentumOk =
            stock.Macd >= stock.MacdSignal
            || (stock.Score >= 62 && stock.Rsi is >= 52m and <= 75m);

        return stock.ParticipationCompliance.IsCompliant
            && stock.Score >= 55
            && stock.ShortHorizonScore >= 50
            && stock.Rsi is >= 42m and <= 74m
            && trendOk
            && momentumOk
            && stock.VolumeChangePercent >= -60m
            && !stock.ProfitChainSuggestSell;
    }

    private static int PreMarketRadarScore(StockAnalysisResult stock)
    {
        var score = 45;
        score += stock.Score >= 70 ? 16 : stock.Score >= 62 ? 11 : 6;
        score += stock.ShortHorizonScore >= 60 ? 14 : 8;
        score += stock.VolumeChangePercent >= 20 ? 12 : stock.VolumeChangePercent >= 0 ? 7 : 2;
        score += stock.Rsi is >= 50m and <= 65m ? 10 : 5;
        score += stock.Close >= stock.Ema20 ? 8 : 3;
        return Math.Clamp(score, 0, 92);
    }

    private static void ApplyProfitChainSell(
        ref SignalRecommendation sameDayRec,
        ref string sameDayLabel,
        ref string sameDaySummary,
        ProfitChainAdvisor.Result chain)
    {
        if (!chain.SuggestSell)
        {
            return;
        }

        if (sameDayRec is SignalRecommendation.StrongSell)
        {
            return;
        }

        sameDayRec = SignalRecommendation.Sell;
        sameDayLabel = "Sat";
        sameDaySummary = string.IsNullOrWhiteSpace(sameDaySummary)
            ? chain.Summary
            : $"{chain.Summary} · önceki: {sameDaySummary}";
    }

    /// <summary>
    /// Seans açık + katılım + gün yeşil: sıkı Al yoksa gevşek fırsat kurulumunu bugün sinyaline yansıt.
    /// </summary>
    private static void ApplyGreenDayOpportunity(
        ref SignalRecommendation sameDayRec,
        ref string sameDayLabel,
        ref string sameDaySummary,
        OpportunityModeAdvisor.Result opportunity,
        decimal? sessionDayChangePercent,
        bool isCompliant)
    {
        if (!isCompliant || !BistMarketHours.IsSessionOpen())
        {
            return;
        }

        if (sameDayRec is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
        {
            return;
        }

        if (sameDayRec is SignalRecommendation.Sell or SignalRecommendation.StrongSell)
        {
            return;
        }

        if (!opportunity.IsCandidate)
        {
            return;
        }

        var day = sessionDayChangePercent ?? 0m;
        if (day < 0m || day > SameDayExitAdvisor.MaxChaseDayPercentOpportunity)
        {
            return;
        }

        // Fırsat kurulumunu ana Al sütununa ancak yeterli geçmiş veriyle al.
        // Aksi durumda yüksek gün yüzdesi, yanlış Al üretmeye fazla yatkın.
        var evidence = ValidatedSignalGate.Evaluate(
            opportunity.HistoricalHitRatePercent,
            opportunity.HistoricalSampleCount);
        if (!evidence.IsVerified)
        {
            return;
        }

        sameDayRec = evidence.IsStrong
            ? SignalRecommendation.StrongBuy
            : SignalRecommendation.Buy;
        sameDayLabel = evidence.IsStrong ? "Güçlü Al" : "Al";
        sameDaySummary =
            $"Yeşil gün fırsat · {evidence.Summary} Açılışta tekrar teyit gerekir.";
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
