namespace Analyzer.Application.Models;

public sealed class AnalysisPersistenceResult
{
    public DateTime StartedAt { get; set; }

    public DateTime CompletedAt { get; set; }

    public int AnalysisCount { get; set; }

    public int SignalCount { get; set; }
}
