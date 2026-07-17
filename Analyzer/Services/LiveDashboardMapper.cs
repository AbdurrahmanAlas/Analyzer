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
        string? errorMessage = null)
    {
        var filtered = DashboardFilters.Apply(
            dashboard.Results,
            onlyParticipationCompliant,
            recommendationFilter);

        var sectorPerformance = filtered
            .GroupBy(x => x.Sector)
            .ToDictionary(
                x => x.Key,
                x => Math.Round(x.Average(y => y.MonthlyPerformancePercent), 2));

        var top = filtered
            .Where(x => x.Recommendation is SignalRecommendation.StrongBuy
                or SignalRecommendation.Buy
                or SignalRecommendation.Hold)
            .Take(10)
            .Select(MapRow)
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
                "Her yenilemede tahmin güncellenir. Sarı tarih = aynı gün (10→kapanış). 10g = ana plan. 2g = iki işlem günü.",
            BacktestNote =
                "Varsayılan: skor≥85, 10 işlem günü. 2g kısa motor ayrı. Rakamlar geçmiş ölçüm; garanti değil.",
            SameDayColumnLabel = BistMarketHours.GetSessionDate().ToString("dd.MM"),
            ShortHorizonColumnLabel = "2g",
            Stocks = filtered.Select(MapRow).ToList(),
            TopOpportunities = top,
            SectorPerformance = sectorPerformance,
            IsSessionOpen = isSessionOpen,
            TodaySignalChanges = todaySignalChanges,
            NextDaySurgeCandidates = nextDaySurge,
            NextDaySurgeTargetDateText = nextDayTarget.ToString("dd.MM.yyyy"),
            NextDaySurgeNote =
                "Sadece katılım uygun. Kapanış kurulumundan ertesi gün ≥+%5; geçmiş isabet ≥%70. Seyrek sinyal. Garanti değil.",
            NextDayPlus2Candidates = nextDayPlus2,
            NextDayPlus2Note =
                "Sadece katılım uygun. Ertesi gün ≥+%1; geçmiş isabet ≥%70. Garanti değil."
        };
    }

    private static LiveStockRow MapRow(StockAnalysisResult stock)
    {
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
            ComplianceStatus = stock.ParticipationCompliance.Status.ToString(),
            ComplianceText = IndexModel.GetComplianceText(stock.ParticipationCompliance.Status),
            ComplianceBadge = IndexModel.GetComplianceBadge(stock.ParticipationCompliance.Status),
            PurificationRateText = IndexModel.GetPurificationRateText(
                stock.ParticipationCompliance.PurificationRatePercent),
            PurificationRateMissing = stock.ParticipationCompliance.IsCompliant &&
                !stock.ParticipationCompliance.PurificationRatePercent.HasValue,
            IntradayMomentumLabel = stock.IntradayMomentumLabel,
            SessionDayChangePercent = stock.SessionDayChangePercent
        };
    }
}
