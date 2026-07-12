namespace Analyzer.Application.Models;

public sealed class BacktestSymbolSummary
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Sector { get; set; } = string.Empty;

    public int SignalCount { get; set; }

    public decimal SuccessRatePercent { get; set; }

    public decimal AverageReturnPercent { get; set; }

    public decimal BestReturnPercent { get; set; }
}
