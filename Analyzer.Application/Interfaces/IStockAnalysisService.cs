using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IStockAnalysisService
{
    Task<StockAnalysisDashboard> AnalyzeAsync(CancellationToken cancellationToken = default);
}
