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

    public int ShortHorizonDays { get; set; } = 3;

    public IReadOnlyList<string> ShortHorizonReasons { get; set; } = Array.Empty<string>();

    /// <summary>Aynı gün kapanış önerisi (sabah al → gün sonu).</summary>
    public SignalRecommendation SameDayRecommendation { get; set; }

    public string SameDayLabel { get; set; } = "Tut";

    public string SameDaySummary { get; set; } = string.Empty;

    public ParticipationComplianceProfile ParticipationCompliance { get; set; } = new();

    public IReadOnlyList<string> Reasons { get; set; } = Array.Empty<string>();

    public bool IsTodayBar { get; set; }

    public decimal? SessionDayChangePercent { get; set; }

    public string IntradayMomentumLabel { get; set; } = string.Empty;
}
