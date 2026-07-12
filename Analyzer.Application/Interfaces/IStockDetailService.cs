using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IStockDetailService
{
    Task<StockDetailDashboard?> GetAsync(
        string symbol,
        CancellationToken cancellationToken = default);
}
