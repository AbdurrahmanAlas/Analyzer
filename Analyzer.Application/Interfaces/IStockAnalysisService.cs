using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IStockAnalysisService
{
    /// <param name="participationOnly">
    /// true: sadece XKTUM katılım hisseleri (hızlı panel). false: tüm takip listesi.
    /// </param>
    Task<StockAnalysisDashboard> AnalyzeAsync(
        CancellationToken cancellationToken = default,
        bool participationOnly = false);
}
