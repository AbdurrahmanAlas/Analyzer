namespace Analyzer.Application.Models;

public sealed class LiveDashboardResponse
{
    public DateTime AnalyzedAt { get; set; }

    public DateTime MarketDataDate { get; set; }

    public bool FromCache { get; set; }

    public bool HasError { get; set; }

    public string? ErrorMessage { get; set; }

    public int AnalyzedStockCount { get; set; }

    public int TrackedStockCount { get; set; }

    public int TotalCount { get; set; }

    public int StrongBuyOrBuyCount { get; set; }

    public decimal AverageScore { get; set; }

    public int CompliantCount { get; set; }

    public string SignalHorizonNote { get; set; } =
        "Al / Güçlü Al hedef vadeyi ~10 işlem günüdür. Gün İçi sütunu ayrıdır.";

    public string BacktestNote { get; set; } =
        "Başarı = skor≥85 sinyalde 10 işlem günü sonra getiri > 0. Backtest sayfasında yeniden ölçülür.";

    public IReadOnlyList<LiveStockRow> Stocks { get; set; } = Array.Empty<LiveStockRow>();

    public IReadOnlyList<LiveStockRow> TopOpportunities { get; set; } = Array.Empty<LiveStockRow>();

    public IReadOnlyDictionary<string, decimal> SectorPerformance { get; set; } =
        new Dictionary<string, decimal>();

    public bool IsSessionOpen { get; set; }

    public IReadOnlyList<IntradaySignalChangeDto> TodaySignalChanges { get; set; } =
        Array.Empty<IntradaySignalChangeDto>();
}

public sealed class LiveStockRow
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Sector { get; set; } = string.Empty;

    public string AnalysisDateText { get; set; } = string.Empty;

    public decimal Open { get; set; }

    public decimal High { get; set; }

    public decimal Low { get; set; }

    public decimal Close { get; set; }

    public decimal PreviousClose { get; set; }

    public decimal Rsi { get; set; }

    public decimal Ema50 { get; set; }

    public decimal Ema200 { get; set; }

    public decimal VolumeChangePercent { get; set; }

    public decimal MonthlyPerformancePercent { get; set; }

    public int Score { get; set; }

    public string Recommendation { get; set; } = string.Empty;

    public string RecommendationText { get; set; } = string.Empty;

    public string RecommendationBadge { get; set; } = string.Empty;

    public int ShortHorizonScore { get; set; }

    public string ShortHorizonRecommendation { get; set; } = string.Empty;

    public string ShortHorizonRecommendationText { get; set; } = string.Empty;

    public string ShortHorizonRecommendationBadge { get; set; } = string.Empty;

    public int ShortHorizonDays { get; set; } = 3;

    public int MediumHorizonDays { get; set; } = 10;

    public string SameDayRecommendation { get; set; } = string.Empty;

    public string SameDayRecommendationText { get; set; } = "Tut";

    public string SameDayRecommendationBadge { get; set; } = "bg-secondary";

    public string SameDaySummary { get; set; } = string.Empty;

    public string ComplianceStatus { get; set; } = string.Empty;

    public string ComplianceText { get; set; } = string.Empty;

    public string ComplianceBadge { get; set; } = string.Empty;

    public string PurificationRateText { get; set; } = string.Empty;

    public bool PurificationRateMissing { get; set; }

    public string IntradayMomentumLabel { get; set; } = string.Empty;

    public decimal? SessionDayChangePercent { get; set; }
}
