using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IDashboardLiveService
{
    Task<(StockAnalysisDashboard Dashboard, bool FromCache)> GetDashboardAsync(
        CancellationToken cancellationToken = default);
}
