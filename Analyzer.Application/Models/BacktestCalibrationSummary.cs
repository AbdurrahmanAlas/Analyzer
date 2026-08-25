namespace Analyzer.Application.Models;

public sealed class BacktestCalibrationSummary
{
    public int SampleCount { get; set; }

    public int RecommendedMinimumScore { get; set; }

    public int RecommendedCandidateCount { get; set; }

    public decimal RecommendedSuccessRatePercent { get; set; }

    public decimal RecommendedAverageReturnPercent { get; set; }

    public decimal BestSuccessRatePercent { get; set; }

    public decimal BestAverageReturnPercent { get; set; }

    public string Reason { get; set; } = string.Empty;

    public IReadOnlyList<BacktestThresholdSnapshot> Thresholds { get; set; } =
        Array.Empty<BacktestThresholdSnapshot>();
}

public sealed class BacktestThresholdSnapshot
{
    public int MinimumScore { get; set; }

    public int CandidateCount { get; set; }

    public decimal SuccessRatePercent { get; set; }

    public decimal AverageReturnPercent { get; set; }
}
