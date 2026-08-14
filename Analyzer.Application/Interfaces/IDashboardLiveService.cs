using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IDashboardLiveService
{
    /// <param name="includeAllStocks">false: katılım hızlı; true: tüm liste.</param>
    /// <param name="asOfDate">Geçmiş/ileri kontrol günü (null = bugün seans).</param>
    Task<(StockAnalysisDashboard Dashboard, bool FromCache, bool IsPending)> GetDashboardAsync(
        CancellationToken cancellationToken = default,
        bool includeAllStocks = false,
        DateTime? asOfDate = null,
        bool forceRefresh = false);
}
