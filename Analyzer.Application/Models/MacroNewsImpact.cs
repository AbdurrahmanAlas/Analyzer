namespace Analyzer.Application.Models;

/// <summary>
/// Fed / TCMB / enflasyon vb. makro haberlerin piyasa etkisi özeti.
/// Yatırım tavsiyesi değildir; oranlara yumuşak bias uygular.
/// </summary>
public sealed class MacroNewsImpact
{
    public string Stance { get; set; } = "Neutral";

    public string StanceLabel { get; set; } = "Nötr";

    public string StanceBadge { get; set; } = "bg-secondary";

    /// <summary>Skora eklenecek puan (−10…+10).</summary>
    public decimal ScoreBias { get; set; }

    /// <summary>Isabet %’ye eklenecek (−8…+8).</summary>
    public decimal HitRateBias { get; set; }

    /// <summary>Tahmini getiri orta değere eklenecek (−0.5…+0.5).</summary>
    public decimal ExpectedGainBiasPercent { get; set; }

    public string Summary { get; set; } = "Makro haber taraması yok veya nötr.";

    public bool HasUpcomingEvent { get; set; }

    public string? UpcomingEventNote { get; set; }

    public DateTime FetchedAt { get; set; }

    public bool FromCache { get; set; }

    public IReadOnlyList<MacroNewsItem> Headlines { get; set; } = Array.Empty<MacroNewsItem>();

    /// <summary>Seçilen güne özel senaryo satırları (Trump/Erdogan/enflasyon…).</summary>
    public IReadOnlyList<string> ScenarioNotes { get; set; } = Array.Empty<string>();

    /// <summary>Hisse / sektör etki özeti.</summary>
    public IReadOnlyList<string> StockImpactNotes { get; set; } = Array.Empty<string>();

    public string? AsOfDateText { get; set; }
}

public sealed class MacroNewsItem
{
    public string Title { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public string Category { get; set; } = "Genel";

    public string SentimentLabel { get; set; } = "Nötr";

    public decimal ImpactScore { get; set; }

    public string? Url { get; set; }

    public DateTime? PublishedAt { get; set; }
}
