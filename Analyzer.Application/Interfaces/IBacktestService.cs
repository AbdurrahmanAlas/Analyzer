using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IBacktestService
{
    Task<BacktestDashboard> RunAsync(
        int horizonTradingDays = 10,
        int minimumScore = 80,
        bool onlyParticipationCompliant = false,
        CancellationToken cancellationToken = default);
}
