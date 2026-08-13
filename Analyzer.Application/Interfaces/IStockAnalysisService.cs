using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IStockAnalysisService
{
    /// <param name="participationOnly">true: sadece XKTUM (hızlı panel).</param>
    /// <param name="asOfDate">Verilirse fiyatlar bu güne kesilir (geçmiş kontrol).</param>
    Task<StockAnalysisDashboard> AnalyzeAsync(
        CancellationToken cancellationToken = default,
        bool participationOnly = false,
        DateTime? asOfDate = null);
}
