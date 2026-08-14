using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IInstantQuoteService
{
    Task<InstantQuoteResponse?> GetLiveQuoteAsync(
        string symbol,
        CancellationToken cancellationToken = default);
}
