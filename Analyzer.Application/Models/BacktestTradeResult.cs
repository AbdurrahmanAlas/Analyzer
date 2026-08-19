using Analyzer.Domain.Enums;

namespace Analyzer.Application.Models;

public sealed class BacktestTradeResult
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Sector { get; set; } = string.Empty;

    public DateTime SignalDate { get; set; }

    public DateTime EntryDate { get; set; }

    public DateTime ExitDate { get; set; }

    public decimal EntryPrice { get; set; }

    public decimal ExitPrice { get; set; }

    public decimal ReturnPercent { get; set; }

    public decimal GrossReturnPercent { get; set; }

    public int Score { get; set; }

    public SignalRecommendation Recommendation { get; set; }

    public bool IsSuccessful => ReturnPercent > 0;
}
