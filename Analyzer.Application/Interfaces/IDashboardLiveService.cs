using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IDashboardLiveService
{
    /// <param name="includeAllStocks">
    /// false (varsayılan): sadece katılım — hızlı açılış.
    /// true: tüm takip listesi (Tüm hisseler tıklanınca).
    /// </param>
    /// <returns>IsPending=true ise analiz arka planda; kısa süre sonra tekrar sor.</returns>
    Task<(StockAnalysisDashboard Dashboard, bool FromCache, bool IsPending)> GetDashboardAsync(
        CancellationToken cancellationToken = default,
        bool includeAllStocks = false);
}
