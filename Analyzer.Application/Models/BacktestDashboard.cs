namespace Analyzer.Application.Models;

public sealed class BacktestDashboard
{
    public int HorizonTradingDays { get; set; }

    public int MinimumScore { get; set; }

    public bool OnlyParticipationCompliant { get; set; }

    public int TotalSignals { get; set; }

    public int SuccessfulSignals { get; set; }

    public decimal SuccessRatePercent { get; set; }

    public decimal AverageReturnPercent { get; set; }

    public decimal BestReturnPercent { get; set; }

    public decimal WorstReturnPercent { get; set; }

    public decimal RoundTripCostPercent { get; set; }

    public BacktestCalibrationSummary Calibration { get; set; } = new();

    public IReadOnlyList<BacktestTradeResult> RecentSignals { get; set; } = Array.Empty<BacktestTradeResult>();

    public IReadOnlyList<BacktestSymbolSummary> SymbolSummaries { get; set; } =
        Array.Empty<BacktestSymbolSummary>();
}
