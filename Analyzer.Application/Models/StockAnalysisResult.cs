using Analyzer.Domain.Enums;

namespace Analyzer.Application.Models;

public sealed class StockAnalysisResult
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Sector { get; set; } = string.Empty;

    public DateTime AnalysisDate { get; set; }

    public decimal Open { get; set; }

    public decimal High { get; set; }

    public decimal Low { get; set; }

    public decimal Close { get; set; }

    public decimal PreviousClose { get; set; }

    public long Volume { get; set; }

    public long AverageVolume20 { get; set; }

    public decimal? SessionOpenPrice { get; set; }

    public long? LiveSessionVolume { get; set; }

    public decimal Rsi { get; set; }

    public decimal Macd { get; set; }

    public decimal MacdSignal { get; set; }

    public decimal Ema20 { get; set; }

    public decimal Ema50 { get; set; }

    public decimal Ema200 { get; set; }

    public decimal BollingerUpper { get; set; }

    public decimal BollingerMiddle { get; set; }

    public decimal BollingerLower { get; set; }

    public decimal MonthlyPerformancePercent { get; set; }

    public decimal SectorPerformancePercent { get; set; }

    public decimal VolumeChangePercent { get; set; }

    public int Score { get; set; }

    public SignalRecommendation Recommendation { get; set; }

    /// <summary>Orta vade hedefi (işlem günü).</summary>
    public int MediumHorizonDays { get; set; } = 10;

    /// <summary>Kısa vade (~2-3 işlem günü) skor.</summary>
    public int ShortHorizonScore { get; set; }

    public SignalRecommendation ShortHorizonRecommendation { get; set; }

    public int ShortHorizonDays { get; set; } = 2;

    public IReadOnlyList<string> ShortHorizonReasons { get; set; } = Array.Empty<string>();

    /// <summary>Aynı gün kapanış önerisi (sabah al → gün sonu).</summary>
    public SignalRecommendation SameDayRecommendation { get; set; }

    public string SameDayLabel { get; set; } = "Bekle";

    public string SameDaySummary { get; set; } = string.Empty;

    /// <summary>hit | miss | pending | na</summary>
    public string PredictionOutcome { get; set; } = "na";

    public string PredictionOutcomeText { get; set; } = string.Empty;

    public decimal? OutcomeReturnPercent { get; set; }

    /// <summary>Al sinyali için ertesi gün açılış-kapanış uygulanabilir brüt getiri.</summary>
    public decimal? OutcomeTradeReturnPercent { get; set; }

    /// <summary>Aynı gün Al kurulumu geçmiş isabet % (hedef ≥+0.8).</summary>
    public decimal SameDayHitRatePercent { get; set; }

    public int SameDayHitSampleCount { get; set; }

    public ParticipationComplianceProfile ParticipationCompliance { get; set; } = new();

    public IReadOnlyList<string> Reasons { get; set; } = Array.Empty<string>();

    public bool IsTodayBar { get; set; }

    public decimal? SessionDayChangePercent { get; set; }

    public string IntradayMomentumLabel { get; set; } = string.Empty;

    /// <summary>Ertesi işlem günü ≥+%5 adayı mı (katılım tablosu).</summary>
    public bool NextDaySurgeCandidate { get; set; }

    public int NextDaySurgeConfidence { get; set; }

    public decimal NextDaySurgeHitRatePercent { get; set; }

    public int NextDaySurgeSampleCount { get; set; }

    public string NextDaySurgeSummary { get; set; } = string.Empty;

    public IReadOnlyList<string> NextDaySurgeReasons { get; set; } = Array.Empty<string>();

    /// <summary>Ertesi işlem günü ≥+%10 kurulumunun geçmişe dayalı olasılık modeli.</summary>
    public bool NextDayTenPercentCandidate { get; set; }
    public int NextDayTenPercentConfidence { get; set; }
    public decimal NextDayTenPercentHitRatePercent { get; set; }
    public int NextDayTenPercentSampleCount { get; set; }
    public string NextDayTenPercentSummary { get; set; } = string.Empty;

    /// <summary>Ertesi işlem günü ≥+%1 adayı mı (katılım tablosu).</summary>
    public bool NextDayPlus2Candidate { get; set; }

    public int NextDayPlus2Confidence { get; set; }

    public decimal NextDayPlus2HitRatePercent { get; set; }

    public int NextDayPlus2SampleCount { get; set; }

    public string NextDayPlus2Summary { get; set; } = string.Empty;

    public IReadOnlyList<string> NextDayPlus2Reasons { get; set; } = Array.Empty<string>();

    /// <summary>Fırsat modu (gevşek) — yarın yükseliş potansiyeli, daha düşük isabet eşiği.</summary>
    public bool OpportunityCandidate { get; set; }

    public bool OpportunityStrong { get; set; }

    public int OpportunityConfidence { get; set; }

    public decimal OpportunityHitRatePercent { get; set; }

    public int OpportunitySampleCount { get; set; }

    public string OpportunitySummary { get; set; } = string.Empty;

    public IReadOnlyList<string> OpportunityReasons { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Varsayılan Al eşiğini geçmeyen, isteğe bağlı "Riskli Al" görünümünde
    /// gösterilecek teknik aday. Kesin işlem sinyali değildir.
    /// </summary>
    public bool RiskyBuyCandidate { get; set; }

    /// <summary>Riskli görünümdeki adayın kaynağı: teknik veya erken hareket radarı.</summary>
    public string RiskyBuyLabel { get; set; } = "Riskli Al";

    public string RiskyBuySummary { get; set; } = string.Empty;

    /// <summary>
    /// Seansın erken bölümündeki olağan dışı ivmeyi izleyen tavan/+%10 radarıdır.
    /// İşlem sinyali, getiri hedefi veya olasılık değildir.
    /// </summary>
    public bool TenPercentRadarCandidate { get; set; }

    public int TenPercentRadarScore { get; set; }

    public string TenPercentRadarSummary { get; set; } = string.Empty;

    /// <summary>room | near | break | fade — kâr zinciri zirve bölgesi.</summary>
    public string ProfitChainZone { get; set; } = string.Empty;

    public string ProfitChainLabel { get; set; } = string.Empty;

    public string ProfitChainSummary { get; set; } = string.Empty;

    public decimal ProfitChainTypicalPeakPercent { get; set; }

    public decimal ProfitChainFadeAfterPeakPercent { get; set; }

    public int ProfitChainSampleCount { get; set; }

    public bool ProfitChainSuggestSell { get; set; }
}
