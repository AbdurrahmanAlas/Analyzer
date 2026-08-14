namespace Analyzer.Application.Models;

/// <summary>Katılım uygun anlık Al / Güçlü Al özeti — seans açıkken bugün, kapalıyken yarın planı.</summary>
public sealed class InstantBuyResponse
{
    public DateTime AnalyzedAt { get; set; }

    public bool FromCache { get; set; }

    public bool IsPending { get; set; }

    public bool IsSessionOpen { get; set; }

    /// <summary>Al | Güçlü Al | Bekle</summary>
    public string Verdict { get; set; } = "Bekle";

    public string VerdictHeadline { get; set; } = "Bekle";

    public string VerdictDetail { get; set; } = string.Empty;

    public IReadOnlyList<InstantBuyItem> Items { get; set; } = Array.Empty<InstantBuyItem>();
}

public sealed class InstantBuyItem
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Signal { get; set; } = "Al";

    public string SignalKey { get; set; } = "Buy";

    public string SignalBadge { get; set; } = "bg-primary";

    public decimal Close { get; set; }

    public decimal? SessionDayChangePercent { get; set; }

    public int? Score { get; set; }

    public string Summary { get; set; } = string.Empty;

    public string? BuyAt { get; set; }

    public string? SellAt { get; set; }
}
