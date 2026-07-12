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
                "Kâr odaklı ana sinyal: 10g Al/Güçlü Al (güncel ~%60 isabet, ort. getiri pozitif). Bugün = aynı gün Tut/Sat.",
            BacktestNote =
                "Varsayılan: skor≥85, 10 işlem günü. 3 gün = kısa motor (~%55–60). Rakamlar geçmiş ölçüm; garanti değil.",
            Stocks = filtered.Select(MapRow).ToList(),
            TopOpportunities = top,
            SectorPerformance = sectorPerformance,
            IsSessionOpen = isSessionOpen,
            TodaySignalChanges = todaySignalChanges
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
