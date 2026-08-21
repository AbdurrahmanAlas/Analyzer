using Analyzer.Application;
using Analyzer.Application.MarketData;
using Analyzer.Application.Models;
using Analyzer.Application.Services;
using Analyzer.Domain.Enums;
using Analyzer.Pages;

namespace Analyzer.Services;

public static class LiveDashboardMapper
{
    public static LiveDashboardResponse Map(
        StockAnalysisDashboard dashboard,
        bool fromCache,
        bool onlyParticipationCompliant,
        SignalRecommendation? recommendationFilter,
        IReadOnlyList<IntradaySignalChangeDto> todaySignalChanges,
        bool isSessionOpen,
        bool hasError = false,
        string? errorMessage = null,
        DateTime? selectedControlDate = null,
        string controlKind = "today")
    {
        var controlOptions = BistMarketHours.GetControlDateOptions();
        var session = controlOptions.First(o => o.Kind == "today").Date;
        var selected = selectedControlDate?.Date ?? session;
        // Öğle sonrası, tarih seçimi değil ayrı bir gün içi kontrol modudur.
        // Bugünün tarihi eşleşse bile "today"e geri düşürme.
        var intradayPlanKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "premarket", "plan10", "plan11", "plan12", "plan13", "plan15", "plan17", "plan18"
        };
        var kind = intradayPlanKinds.Contains(controlKind)
            ? controlKind.ToLowerInvariant()
            : controlOptions.FirstOrDefault(o => o.Date == selected)?.Kind ?? controlKind;
        var showOutcome = kind == "past";

        var filtered = DashboardFilters.Apply(
            dashboard.Results,
            onlyParticipationCompliant,
            recommendationFilter);

        var sectorPerformance = filtered
            .GroupBy(x => x.Sector)
            .ToDictionary(
                x => x.Key,
                x => Math.Round(x.Average(y => y.MonthlyPerformancePercent), 2));

        var dailyPlan = DailyTradePlanBuilder.Build(dashboard.Results, isSessionOpen);
        MacroNewsImpactApplier.ApplyToPlan(dailyPlan, dashboard.MacroNews);

        var tomorrowMap = dailyPlan.Buys
            .Concat(dailyPlan.OpportunityBuys)
            .GroupBy(b => b.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var macro = dashboard.MacroNews ?? new MacroNewsImpact();

        LiveStockRow Map(StockAnalysisResult x)
        {
            tomorrowMap.TryGetValue(x.Symbol, out var planItem);
            return MapRow(x, planItem, macro);
        }

        var top = filtered
            .Where(x => x.Recommendation is SignalRecommendation.StrongBuy
                or SignalRecommendation.Buy)
            .Take(10)
            .Select(Map)
            .ToList();

        var nextDayTarget = BistMarketHours.GetNextTradingSessionDate();
        var nextDaySurge = dashboard.Results
            .Where(x => x.ParticipationCompliance.IsCompliant && x.NextDaySurgeCandidate)
            .OrderByDescending(x => x.NextDaySurgeHitRatePercent)
            .ThenByDescending(x => x.NextDaySurgeConfidence)
            .ThenByDescending(x => x.NextDaySurgeSampleCount)
            .Take(12)
            .Select(x => new NextDaySurgeRow
            {
                Symbol = x.Symbol,
                Name = x.Name,
                Sector = x.Sector,
                Close = x.Close,
                SessionDayChangePercent = x.SessionDayChangePercent,
                Confidence = x.NextDaySurgeConfidence,
                HitRatePercent = x.NextDaySurgeHitRatePercent,
                SampleCount = x.NextDaySurgeSampleCount,
                TargetMovePercent = NextDaySurgeAdvisor.TargetMovePercent5,
                Summary = x.NextDaySurgeSummary,
                Reasons = x.NextDaySurgeReasons,
                AnalysisDateText = x.AnalysisDate.ToString("dd.MM.yyyy")
            })
            .ToList();

        var nextDayPlus2 = dashboard.Results
            .Where(x => x.ParticipationCompliance.IsCompliant && x.NextDayPlus2Candidate)
            .OrderByDescending(x => x.NextDayPlus2HitRatePercent)
            .ThenByDescending(x => x.NextDayPlus2Confidence)
            .ThenByDescending(x => x.NextDayPlus2SampleCount)
            .Take(15)
            .Select(x => new NextDaySurgeRow
            {
                Symbol = x.Symbol,
                Name = x.Name,
                Sector = x.Sector,
                Close = x.Close,
                SessionDayChangePercent = x.SessionDayChangePercent,
                Confidence = x.NextDayPlus2Confidence,
                HitRatePercent = x.NextDayPlus2HitRatePercent,
                SampleCount = x.NextDayPlus2SampleCount,
                TargetMovePercent = NextDaySurgeAdvisor.TargetMovePercent2,
                Summary = x.NextDayPlus2Summary,
                Reasons = x.NextDayPlus2Reasons,
                AnalysisDateText = x.AnalysisDate.ToString("dd.MM.yyyy")
            })
            .ToList();

        var sameDayBuys = dashboard.Results
            .Where(x => x.ParticipationCompliance.IsCompliant &&
                        x.SameDayRecommendation is SignalRecommendation.Buy
                            or SignalRecommendation.StrongBuy
                            or SignalRecommendation.Sell
                            or SignalRecommendation.StrongSell)
            .OrderBy(x => TechnicalScoreEngine.GetRecommendationSortRank(x.SameDayRecommendation))
            .ThenByDescending(x => x.SessionDayChangePercent ?? -999m)
            .Take(20)
            .Select(Map)
            .ToList();

        return new LiveDashboardResponse
        {
            AnalyzedAt = dashboard.AnalyzedAt == default ? DateTime.Now : dashboard.AnalyzedAt,
            MarketDataDate = dashboard.AnalysisDate,
            FromCache = fromCache,
            HasError = hasError,
            ErrorMessage = errorMessage,
            AnalyzedStockCount = dashboard.Results.Count,
            TrackedStockCount = BistTrackedStocks.All.Count,
            TotalCount = filtered.Count,
            StrongBuyOrBuyCount = filtered.Count(x =>
                x.Recommendation is SignalRecommendation.StrongBuy or SignalRecommendation.Buy),
            AverageScore = filtered.Count == 0 ? 0 : Math.Round(filtered.Average(x => (decimal)x.Score), 0),
            CompliantCount = filtered.Count(x => x.ParticipationCompliance.IsCompliant),
            SignalHorizonNote =
                "GÜNLÜK KÂR (katılım): plan tablosu · hisse başına Al/Sat saati. 10g haftalık.",
            BacktestNote =
                "Varsayılan: skor≥85, 10 işlem günü. Günlük flip için katılım planına bak. Garanti değil.",
            SameDayColumnLabel = isSessionOpen
                ? $"Bugün {BistMarketHours.GetSessionDate():dd.MM}"
                : BistMarketHours.GetSessionDate().ToString("dd.MM"),
            ShortHorizonColumnLabel = "2g",
            Stocks = filtered.Select(Map).ToList(),
            TopOpportunities = top,
            SectorPerformance = sectorPerformance,
            IsSessionOpen = isSessionOpen,
            ShowTodaySignalColumn = isSessionOpen,
            TodaySignalChanges = todaySignalChanges,
            NextDaySurgeCandidates = nextDaySurge,
            NextDaySurgeTargetDateText = nextDayTarget.ToString("dd.MM.yyyy"),
            NextDaySurgeNote =
                "Sadece katılım. Yarın ≥+%5; geçmiş isabet ≥%65. Garanti değil.",
            NextDayPlus2Candidates = nextDayPlus2,
            NextDayPlus2Note =
                "Sadece katılım. Yarın ≥+%1; geçmiş isabet ≥%60. Garanti değil.",
            SameDayBuyCandidates = sameDayBuys,
            SameDayBuyNote =
                "Al ≥%55 · Güçlü Al ≥%65 · peşinden koşma +%3,5 (fırsat +%5,8). Yeşil günde gevşek kurulum. Garanti değil.",
            DailyTradePlan = dailyPlan,
            ParticipationBoard = DailyTradePlanBuilder.BuildParticipationBoard(dashboard.Results, dailyPlan, macro, kind),
            MorningChecklist = DailyTradePlanBuilder.BuildMorningChecklist(dailyPlan),
            OpportunityNote =
                "Fırsat: isabet ≥%55. Daha çok aday, daha yüksek hata riski. Garanti değil.",
            MacroNews = macro,
            SelectedControlDate = selected.ToString("yyyy-MM-dd"),
            SelectedControlKind = kind,
            ShowPredictionOutcome = showOutcome,
            HistoricalSummary = BuildHistoricalSummary(dashboard.Results, showOutcome),
            ControlDates = controlOptions
                .Select(o => new ControlDateDto
                {
                    Value = o.Date.ToString("yyyy-MM-dd"),
                    Label = o.Label,
                    Kind = o.Kind
                })
                .ToList()
        };
    }

    private static LiveStockRow MapRow(
        StockAnalysisResult stock,
        DailyTradePlanItem? tomorrowPlan,
        MacroNewsImpact macroNews)
    {
        var tomorrow = SignalWhyBuilder.ResolveTomorrow(stock, tomorrowPlan);
        var timing = ResolveTodayTiming(stock);
        return new LiveStockRow
        {
            Symbol = stock.Symbol,
            Name = stock.Name,
            Sector = stock.Sector,
            AnalysisDateText = stock.AnalysisDate.ToString("dd.MM.yyyy"),
            Open = stock.Open,
            High = stock.High,
            Low = stock.Low,
            Close = stock.Close,
            PreviousClose = stock.PreviousClose,
            Rsi = stock.Rsi,
            Ema50 = stock.Ema50,
            Ema200 = stock.Ema200,
            VolumeChangePercent = stock.VolumeChangePercent,
            MonthlyPerformancePercent = stock.MonthlyPerformancePercent,
            Score = stock.Score,
            Recommendation = stock.Recommendation.ToString(),
            RecommendationText = IndexModel.GetRecommendationText(stock.Recommendation),
            RecommendationBadge = IndexModel.GetRecommendationBadge(stock.Recommendation),
            ShortHorizonScore = stock.ShortHorizonScore,
            ShortHorizonRecommendation = stock.ShortHorizonRecommendation.ToString(),
            ShortHorizonRecommendationText = IndexModel.GetRecommendationText(stock.ShortHorizonRecommendation),
            ShortHorizonRecommendationBadge = IndexModel.GetRecommendationBadge(stock.ShortHorizonRecommendation),
            ShortHorizonDays = stock.ShortHorizonDays,
            MediumHorizonDays = stock.MediumHorizonDays,
            SameDayRecommendation = stock.SameDayRecommendation.ToString(),
            SameDayRecommendationText = stock.SameDayLabel,
            SameDayRecommendationBadge = IndexModel.GetRecommendationBadge(stock.SameDayRecommendation),
            SameDaySummary = stock.SameDaySummary,
            SameDayHitRatePercent = stock.SameDayHitRatePercent,
            SameDayHitSampleCount = stock.SameDayHitSampleCount,
            TodayBuyAt = timing.BuyAt,
            TodaySellAt = timing.SellAt,
            TodayTimingNote = timing.Note,
            TodayTimingConfirmed = timing.Confirmed,
            TomorrowRecommendation = tomorrow.Rec,
            TomorrowRecommendationText = tomorrow.Text,
            TomorrowRecommendationBadge = tomorrow.Badge,
            TomorrowSummary = tomorrow.Summary,
            TomorrowHitRatePercent = tomorrow.Hit,
            SignalWhyLines = SignalWhyBuilder.Build(stock, tomorrowPlan, macroNews),
            ComplianceStatus = stock.ParticipationCompliance.Status.ToString(),
            ComplianceText = IndexModel.GetComplianceText(stock.ParticipationCompliance.Status),
            ComplianceBadge = IndexModel.GetComplianceBadge(stock.ParticipationCompliance.Status),
            PurificationRateText = IndexModel.GetPurificationRateText(
                stock.ParticipationCompliance.PurificationRatePercent),
            PurificationRateMissing = stock.ParticipationCompliance.IsCompliant &&
                !stock.ParticipationCompliance.PurificationRatePercent.HasValue,
            IntradayMomentumLabel = stock.IntradayMomentumLabel,
            SessionDayChangePercent = stock.SessionDayChangePercent,
            PredictionOutcome = stock.PredictionOutcome,
            PredictionOutcomeText = stock.PredictionOutcomeText,
            OutcomeReturnPercent = stock.OutcomeReturnPercent,
            OutcomeTradeReturnPercent = stock.OutcomeTradeReturnPercent,
            ProfitChainZone = stock.ProfitChainZone,
            ProfitChainLabel = stock.ProfitChainLabel,
            ProfitChainSummary = stock.ProfitChainSummary,
            ProfitChainTypicalPeakPercent = stock.ProfitChainTypicalPeakPercent,
            ProfitChainSuggestSell = stock.ProfitChainSuggestSell
        };
    }

    private static HistoricalPredictionSummary BuildHistoricalSummary(
        IReadOnlyList<StockAnalysisResult> results,
        bool showOutcome)
    {
        if (!showOutcome)
        {
            return new HistoricalPredictionSummary();
        }

        var buySignals = results
            .Where(x => x.SameDayRecommendation is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
            .ToList();
        var actualRisers = results
            .Where(x => x.OutcomeReturnPercent >= PredictionOutcomeEvaluator.BuyHitThresholdPercent)
            .ToList();
        var captured = actualRisers.Count(x =>
            x.SameDayRecommendation is SignalRecommendation.Buy or SignalRecommendation.StrongBuy);
        var pricedTrades = buySignals
            .Where(x => x.OutcomeTradeReturnPercent.HasValue)
            .ToList();
        var netReturns = pricedTrades
            .Select(x => x.OutcomeTradeReturnPercent!.Value - HistoricalPredictionSummary.RoundTripCostPercent)
            .ToList();

        return new HistoricalPredictionSummary
        {
            BuySignalCount = buySignals.Count,
            BuyRoseCount = buySignals.Count(x => x.OutcomeReturnPercent >= PredictionOutcomeEvaluator.BuyHitThresholdPercent),
            BuyFellCount = buySignals.Count(x => x.OutcomeReturnPercent < PredictionOutcomeEvaluator.BuyHitThresholdPercent),
            ActualRiserCount = actualRisers.Count,
            CapturedRiserCount = captured,
            CaptureRatePercent = actualRisers.Count == 0
                ? 0m
                : Math.Round(100m * captured / actualRisers.Count, 1),
            NetTotalReturnPercent = netReturns.Count == 0 ? 0m : Math.Round(netReturns.Sum(), 2),
            NetAverageReturnPercent = netReturns.Count == 0 ? 0m : Math.Round(netReturns.Average(), 2),
            PricedTradeCount = netReturns.Count
        };
    }

    private static (string BuyAt, string SellAt, string Note, bool Confirmed) ResolveTodayTiming(
        StockAnalysisResult stock)
    {
        var day = stock.SessionDayChangePercent;
        var strongBuy = stock.SameDayRecommendation == SignalRecommendation.StrongBuy;
        var buy = stock.SameDayRecommendation == SignalRecommendation.Buy;
        var sell = stock.SameDayRecommendation is SignalRecommendation.Sell or SignalRecommendation.StrongSell;
        var hit = stock.SameDayHitRatePercent;

        if (sell)
        {
            return ("Alma", "Şimdi", "Negatif teknik sinyal; yeni pozisyon açma.", true);
        }

        // Gün içinde +%3 üzerindeki harekette, yüksek skor dahi olsa geriden
        // alım yaptırılmaz; fiyatın yeniden teyit vermesi beklenir.
        var chasing = day is > 3m;
        if ((strongBuy || buy) && !chasing && stock.Score >= 70 && hit >= 55m)
        {
            var sellAt = strongBuy && (stock.Score >= 85 || hit >= 70m)
                ? "15:45"
                : stock.Score >= 80 || hit >= 65m ? "15:15" : "14:30";
            return ("Şimdi", sellAt,
                $"Skor {stock.Score} · geçmiş aynı-gün isabet %{hit:N0} · her yenilemede tekrar teyit et.", true);
        }

        if (chasing)
        {
            return ("Alma", "—", $"Günlük hareket +%{day:N1}; peşinden koşma, geri çekilme teyidi bekle.", false);
        }

        if (stock.Score >= 70 || (day is > 1m && stock.VolumeChangePercent > 0))
        {
            return ("Tetik bekle", "—", "Fiyat/hacim teyidi gelirse Al sinyaline döner; şu an işlem yok.", false);
        }

        return ("İşlem yok", "—", "Skor veya geçmiş isabet bugün için yeterli değil.", false);
    }
}
