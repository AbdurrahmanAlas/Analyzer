using Analyzer.Application.Models;
using Analyzer.Application.Services;
using Analyzer.Domain.Enums;

namespace Analyzer.Application;

public static class DashboardFilters
{
    public static IReadOnlyList<StockAnalysisResult> Apply(
        IEnumerable<StockAnalysisResult> results,
        bool onlyParticipationCompliant,
        SignalRecommendation? recommendationFilter)
    {
        var filtered = results;

        if (onlyParticipationCompliant)
        {
            filtered = filtered.Where(x => x.ParticipationCompliance.IsCompliant);
        }

        if (recommendationFilter.HasValue)
        {
            filtered = filtered.Where(x => x.Recommendation == recommendationFilter.Value);
        }

        return filtered
            .OrderBy(x => TechnicalScoreEngine.GetRecommendationSortRank(x.Recommendation))
            .ThenByDescending(x => x.Score)
            .ThenBy(x => x.Symbol)
            .ToList();
    }
}
