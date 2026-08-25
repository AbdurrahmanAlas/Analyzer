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
        "10g = ~10 gün plan. Sarı tarih sütunu = aynı gün tahmini (Al/Sat). 2g = iki işlem günü.";

    public string BacktestNote { get; set; } =
        "Başarı = backtestte seçilen skor eşiğindeki sinyalin 10 işlem günü sonra net getirisi > 0. Backtest sayfasında yeniden ölçülür.";

    /// <summary>Aynı gün sütun başlığı — örn. 15.07</summary>
    public string SameDayColumnLabel { get; set; } = "Bugün";

    /// <summary>Kısa vade sütun başlığı — örn. 2g</summary>
    public string ShortHorizonColumnLabel { get; set; } = "2g";

    public IReadOnlyList<LiveStockRow> Stocks { get; set; } = Array.Empty<LiveStockRow>();

    public IReadOnlyList<LiveStockRow> TopOpportunities { get; set; } = Array.Empty<LiveStockRow>();

    public IReadOnlyDictionary<string, decimal> SectorPerformance { get; set; } =
        new Dictionary<string, decimal>();

    public bool IsSessionOpen { get; set; }

    public IReadOnlyList<IntradaySignalChangeDto> TodaySignalChanges { get; set; } =
        Array.Empty<IntradaySignalChangeDto>();

    /// <summary>Katılım uygun · ertesi gün ≥+%5 adayları (sıkı kurulum + geçmiş isabet).</summary>
    public IReadOnlyList<NextDaySurgeRow> NextDaySurgeCandidates { get; set; } =
        Array.Empty<NextDaySurgeRow>();

    public string NextDaySurgeTargetDateText { get; set; } = string.Empty;

    public string NextDaySurgeNote { get; set; } =
        "Sadece katılım uygun hisseler. Kurulum + bu hissede geçmişte aynı setup’ın yeterli isabeti gerekir. Garanti değildir.";

    /// <summary>Katılım uygun · ertesi gün ≥+%1 adayları.</summary>
    public IReadOnlyList<NextDaySurgeRow> NextDayPlus2Candidates { get; set; } =
        Array.Empty<NextDaySurgeRow>();

    public string NextDayPlus2Note { get; set; } =
        "Sadece katılım uygun. Ertesi gün hedefi; geçmiş isabet ve Wilson alt sınırı birlikte değerlendirilir. Garanti değildir.";

    /// <summary>Bugün aynı gün Al / Güçlü Al (katılım uygun) — günlük kâr adayları.</summary>
    public IReadOnlyList<LiveStockRow> SameDayBuyCandidates { get; set; } =
        Array.Empty<LiveStockRow>();

    public string SameDayBuyNote { get; set; } =
        "Al / Güçlü Al eşiği tarihsel isabetle kalibre edilir. Gün yükselmişse peşinden koşma. Garanti değil.";

    public DailyTradePlan DailyTradePlan { get; set; } = new();

    /// <summary>Katılım uygun hisselerin ayrı canlı panosu.</summary>
    public IReadOnlyList<ParticipationBoardRow> ParticipationBoard { get; set; } =
        Array.Empty<ParticipationBoardRow>();

    /// <summary>Gün başı tek sefer: Al listesi + Sat alarmları (alıp bekletme değil).</summary>
    public MorningOneShotChecklist MorningChecklist { get; set; } = new();

    public string OpportunityNote { get; set; } =
        "Fırsat modu: katılım · gevşek kurulum · isabet ≥%55. Daha çok aday, daha yüksek hata riski. Garanti değil.";

    public int CalibrationRecommendedMinimumScore { get; set; }

    public string CalibrationSummary { get; set; } = string.Empty;

    public string CalibrationDetail { get; set; } = string.Empty;

    public int CalibrationStrongBuyCount { get; set; }

    public int CalibrationBuyCount { get; set; }

    public int CalibrationSellCount { get; set; }

    /// <summary>Makro haber tarama (Fed / TCMB / enflasyon) ve oran bias’ı.</summary>
    public MacroNewsImpact MacroNews { get; set; } = new();

    /// <summary>Seans açıkken “Bugün” sinyal sütunu göster.</summary>
    public bool ShowTodaySignalColumn { get; set; }

    /// <summary>Tüm takip listesi yüklendi mi (lazy).</summary>
    public bool AllStocksLoaded { get; set; }

    /// <summary>Analiz arka planda sürüyor — istemci kısa süre sonra tekrar sormalı.</summary>
    public bool IsPending { get; set; }

    public string SelectedControlDate { get; set; } = string.Empty;

    public string SelectedControlKind { get; set; } = "today";

    public IReadOnlyList<ControlDateDto> ControlDates { get; set; } = Array.Empty<ControlDateDto>();

    public bool ShowPredictionOutcome { get; set; }

    public HistoricalPredictionSummary HistoricalSummary { get; set; } = new();
}

public sealed class HistoricalPredictionSummary
{
    public const decimal RoundTripCostPercent = 0.30m;

    public int BuySignalCount { get; set; }

    public int BuyRoseCount { get; set; }

    public int BuyFellCount { get; set; }

    public int ActualRiserCount { get; set; }

    public int CapturedRiserCount { get; set; }

    public decimal CaptureRatePercent { get; set; }

    public decimal NetTotalReturnPercent { get; set; }

    public decimal NetAverageReturnPercent { get; set; }

    public int PricedTradeCount { get; set; }
}

public sealed class ControlDateDto
{
    public string Value { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public string Kind { get; set; } = "today";
}

public sealed class NextDaySurgeRow
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Sector { get; set; } = string.Empty;

    public decimal Close { get; set; }

    public decimal? SessionDayChangePercent { get; set; }

    public int Confidence { get; set; }

    public decimal HitRatePercent { get; set; }

    public int SampleCount { get; set; }

    public decimal TargetMovePercent { get; set; } = 5m;

    public string Summary { get; set; } = string.Empty;

    public IReadOnlyList<string> Reasons { get; set; } = Array.Empty<string>();

    public string AnalysisDateText { get; set; } = string.Empty;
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

    public decimal? SessionOpenPrice { get; set; }

    public long? LiveSessionVolume { get; set; }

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

    public int ShortHorizonDays { get; set; } = 2;

    public int MediumHorizonDays { get; set; } = 10;

    public string SameDayRecommendation { get; set; } = string.Empty;

    public string SameDayRecommendationText { get; set; } = "Bekle";

    public string SameDayRecommendationBadge { get; set; } = "bg-secondary";

    public string SameDaySummary { get; set; } = string.Empty;

    public decimal SameDayHitRatePercent { get; set; }

    public int SameDayHitSampleCount { get; set; }

    /// <summary>Seans içi karar için dinamik zaman planı; teyit yoksa işlem saati değil, tetik notudur.</summary>
    public string TodayBuyAt { get; set; } = string.Empty;

    public string TodaySellAt { get; set; } = string.Empty;

    public string TodayTimingNote { get; set; } = string.Empty;

    public bool TodayTimingConfirmed { get; set; }

    /// <summary>Yarın (sonraki işlem günü) plan sinyali.</summary>
    public string TomorrowRecommendation { get; set; } = "Hold";

    public string TomorrowRecommendationText { get; set; } = "Bekle";

    public string TomorrowRecommendationBadge { get; set; } = "bg-secondary";

    public string TomorrowSummary { get; set; } = string.Empty;

    public decimal TomorrowHitRatePercent { get; set; }

    /// <summary>Göz ikonu popup satırları — neden Al/Güçlü Al.</summary>
    public IReadOnlyList<string> SignalWhyLines { get; set; } = Array.Empty<string>();

    public string ComplianceStatus { get; set; } = string.Empty;

    public string ComplianceText { get; set; } = string.Empty;

    public string ComplianceBadge { get; set; } = string.Empty;

    public string PurificationRateText { get; set; } = string.Empty;

    public bool PurificationRateMissing { get; set; }

    public string IntradayMomentumLabel { get; set; } = string.Empty;

    public decimal? SessionDayChangePercent { get; set; }

    /// <summary>hit | miss | pending | na</summary>
    public string PredictionOutcome { get; set; } = "na";

    public string PredictionOutcomeText { get; set; } = string.Empty;

    public decimal? OutcomeReturnPercent { get; set; }

    public decimal? OutcomeTradeReturnPercent { get; set; }

    public string ProfitChainZone { get; set; } = string.Empty;

    public string ProfitChainLabel { get; set; } = string.Empty;

    public string ProfitChainSummary { get; set; } = string.Empty;

    public decimal ProfitChainTypicalPeakPercent { get; set; }

    public bool ProfitChainSuggestSell { get; set; }
}
