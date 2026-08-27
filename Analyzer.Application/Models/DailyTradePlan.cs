namespace Analyzer.Application.Models;

/// <summary>
/// Günlük flip planı — sadece katılım uygun. Hisse başına değişken Al/Sat saati.
/// </summary>
public sealed class DailyTradePlan
{
    public string TradeDateText { get; set; } = string.Empty;

    public string BuyTimeText { get; set; } = "10:15";

    /// <summary>Listedeki satış saatleri aralığı özeti — örn. 13:00–15:30</summary>
    public string SellTimeRangeText { get; set; } = string.Empty;

    public string HardExitTimeText { get; set; } = "16:00";

    public IReadOnlyList<string> CheckpointTimes { get; set; } =
        Array.Empty<string>();

    public string ModeLabel { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public IReadOnlyList<string> Steps { get; set; } = Array.Empty<string>();

    public IReadOnlyList<DailyTradePlanItem> Buys { get; set; } = Array.Empty<DailyTradePlanItem>();

    /// <summary>Fırsat modu adayları (sıkı plandan ayrı, daha gevşek).</summary>
    public IReadOnlyList<DailyTradePlanItem> OpportunityBuys { get; set; } =
        Array.Empty<DailyTradePlanItem>();

    /// <summary>En sıkı teknik teyit ve yeterli geçmiş örnekten geçen dar liste.</summary>
    public IReadOnlyList<DailyTradePlanItem> StrongestBuys { get; set; } =
        Array.Empty<DailyTradePlanItem>();

    public string StrongestBuySummary { get; set; } = string.Empty;

    public string OpportunitySummary { get; set; } = string.Empty;
}

public sealed class DailyTradePlanItem
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Sector { get; set; } = string.Empty;

    public decimal Close { get; set; }

    public string SignalText { get; set; } = "Al";

    public string SignalBadge { get; set; } = "bg-success";

    public string Source { get; set; } = string.Empty;

    public string BuyAt { get; set; } = "10:15";

    /// <summary>Bu hisse için net satış saati (değişken).</summary>
    public string SellAt { get; set; } = "14:00";

    public string AlarmText { get; set; } = string.Empty;

    public string SellPlan { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public decimal? HitRatePercent { get; set; }

    /// <summary>Kısa metin — %72 veya ~%58</summary>
    public string HitRateText { get; set; } = string.Empty;

    public int? Confidence { get; set; }

    /// <summary>Tahmini gün içi / hedef getiri (orta değer, %). Garanti değil.</summary>
    public decimal ExpectedGainPercent { get; set; }

    /// <summary>Görünen metin — örn. ≈ +%1.5</summary>
    public string ExpectedGainText { get; set; } = string.Empty;

    /// <summary>Aralık — örn. +%0.8 … +%2.0</summary>
    public string ExpectedGainRangeText { get; set; } = string.Empty;

    public string RowTone { get; set; } = "tone-al";

    public bool IsOpportunity { get; set; }
}

/// <summary>Katılım uygun hisselerin canlı panosu.</summary>
public sealed class ParticipationBoardRow
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Sector { get; set; } = string.Empty;

    public decimal Open { get; set; }

    public decimal Close { get; set; }

    public decimal? SessionOpenPrice { get; set; }

    public decimal High { get; set; }

    public decimal Low { get; set; }

    public decimal? SessionDayChangePercent { get; set; }

    public string SameDayText { get; set; } = "Bekle";

    public string SameDayBadge { get; set; } = "bg-secondary";

    /// <summary>Filtreleme için kararın ham türü; ekrandaki metinden bağımsız tutulur.</summary>
    public string SameDayDecision { get; set; } = "Hold";

    public bool RiskyBuyCandidate { get; set; }

    public string RiskyBuyLabel { get; set; } = "Riskli Al";

    public string RiskyBuyNote { get; set; } = string.Empty;

    public bool TenPercentRadarCandidate { get; set; }

    public int TenPercentRadarScore { get; set; }

    public string TenPercentRadarNote { get; set; } = string.Empty;

    /// <summary>Piyasa öncesinde yalnız sonraki seans için hesaplanan ≥+%1/+%2 adayı.</summary>
    public bool NextSessionPlus2Candidate { get; set; }

    public int NextSessionPlus2Confidence { get; set; }

    public decimal NextSessionPlus2HitRatePercent { get; set; }

    public int NextSessionPlus2SampleCount { get; set; }

    /// <summary>Yarın planı / fırsat sinyali (varsa).</summary>
    public string PlanSignalText { get; set; } = string.Empty;

    public string PlanSignalBadge { get; set; } = string.Empty;

    public string PlanBuyAt { get; set; } = string.Empty;

    public string PlanSellAt { get; set; } = string.Empty;

    /// <summary>Bugün görünümünde kullanılan tek karar motorunun zaman planı.</summary>
    public string TodayBuyAt { get; set; } = string.Empty;

    public string TodaySellAt { get; set; } = string.Empty;

    public string TodayTimingNote { get; set; } = string.Empty;

    public bool TodayTimingConfirmed { get; set; }

    /// <summary>Şu anki fiyattan seans kapanışına (18:00) model yön tahmini.</summary>
    public string EodForecastText { get; set; } = "Belirsiz";

    public string EodCloseEstimateText { get; set; } = "—";

    public string EodForecastNote { get; set; } = string.Empty;

    public string EodForecastTone { get; set; } = "neutral";

    /// <summary>Kapanış sonrası hesaplanan, sonraki işlem gününün kapanış yön modeli.</summary>
    public string TomorrowSignalText { get; set; } = "Bekle";

    public string TomorrowSignalBadge { get; set; } = "bg-secondary";

    public string TomorrowCloseEstimateText { get; set; } = "—";

    public string TomorrowForecastText { get; set; } = "Belirsiz";

    /// <summary>Kalibre edilmiş garanti olasılığı değil; model güven puanı.</summary>
    public int TomorrowConfidence { get; set; }

    public string TomorrowForecastNote { get; set; } = string.Empty;

    public string TomorrowBuyAt { get; set; } = "—";

    public string TomorrowSellAt { get; set; } = "—";

    public string ExpectedGainText { get; set; } = string.Empty;

    public string HitRateText { get; set; } = string.Empty;

    public bool InDailyPlan { get; set; }

    public bool InOpportunityPlan { get; set; }

    public string ToneClass { get; set; } = "tone-neutral";

    public string PredictionOutcome { get; set; } = "na";

    public string PredictionOutcomeText { get; set; } = string.Empty;

    public string ProfitChainZone { get; set; } = string.Empty;

    public string ProfitChainLabel { get; set; } = string.Empty;

    public string ProfitChainSummary { get; set; } = string.Empty;

    public bool ProfitChainSuggestSell { get; set; }

    public decimal ProfitChainTypicalPeakPercent { get; set; }

    public string ActionText { get; set; } = string.Empty;

    public string PeakHint { get; set; } = "—";

    /// <summary>Rozet üzerine gelince gösterilen gerekçe satırları.</summary>
    public IReadOnlyList<string> WhyLines { get; set; } = Array.Empty<string>();
}

/// <summary>
/// Sabah bir kez bak: alarm kur, paneli kapat. Alıp bekletmek değil — aynı gün sat.
/// </summary>
public sealed class MorningOneShotChecklist
{
    public string TradeDateText { get; set; } = string.Empty;

    public string Headline { get; set; } =
        "Sabah bir kez bak → alarm kur → paneli kapat. Alıp bekletme; satış saatinde çık.";

    public string BuyTimeText { get; set; } = "10:15";

    public string BuySummary { get; set; } = string.Empty;

    public string HardExitTimeText { get; set; } = "16:00";

    public string CopyText { get; set; } = string.Empty;

    public IReadOnlyList<MorningAlarmItem> Items { get; set; } = Array.Empty<MorningAlarmItem>();
}

public sealed class MorningAlarmItem
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string SignalText { get; set; } = "Al";

    public string BuyAt { get; set; } = "10:15";

    public string SellAt { get; set; } = string.Empty;

    public string ExpectedGainText { get; set; } = string.Empty;

    public string HitRateText { get; set; } = string.Empty;

    public string Line { get; set; } = string.Empty;
}
