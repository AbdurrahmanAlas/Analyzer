using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IIntradaySignalTracker
{
    Task TrackAsync(
        IReadOnlyList<StockAnalysisResult> results,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IntradaySignalChangeDto>> GetTodayChangesAsync(
        CancellationToken cancellationToken = default);
}
