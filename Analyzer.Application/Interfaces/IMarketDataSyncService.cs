using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IMarketDataSyncService
{
    Task<MarketDataSyncResult> SyncAsync(
        int tradingDays = 260,
        CancellationToken cancellationToken = default);
}
