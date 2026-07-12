namespace Analyzer.Application.Models;

public sealed class MarketDataSyncResult
{
    public DateTime StartedAt { get; set; }

    public DateTime CompletedAt { get; set; }

    public int RequestedTradingDays { get; set; }

    public int StockCount { get; set; }

    public int SavedPriceCount { get; set; }

    public IReadOnlyList<string> Warnings { get; set; } = Array.Empty<string>();
}
