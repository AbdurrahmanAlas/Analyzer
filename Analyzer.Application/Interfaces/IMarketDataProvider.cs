using Analyzer.Application.Models;
using Analyzer.Domain.Entities;

namespace Analyzer.Application.Interfaces;

public interface IMarketDataProvider
{
    Task<IReadOnlyList<BistStockDefinition>> GetTrackedStocksAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StockPrice>> GetHistoricalPricesAsync(
        BistStockDefinition stock,
        int tradingDays,
        CancellationToken cancellationToken = default);
}
