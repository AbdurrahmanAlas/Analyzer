namespace Analyzer.Application.Models;

public sealed class StockAnalysisDashboard
{
    public DateTime AnalysisDate { get; set; }

    public DateTime AnalyzedAt { get; set; }

    public IReadOnlyList<StockAnalysisResult> Results { get; set; } = Array.Empty<StockAnalysisResult>();

    public IReadOnlyList<StockAnalysisResult> TopOpportunities { get; set; } = Array.Empty<StockAnalysisResult>();

    public IReadOnlyDictionary<string, decimal> SectorPerformance { get; set; } =
        new Dictionary<string, decimal>();

    /// <summary>Fed / TCMB / enflasyon haber etkisi (oran bias).</summary>
    public MacroNewsImpact MacroNews { get; set; } = new();
}
