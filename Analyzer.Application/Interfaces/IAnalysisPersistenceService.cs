using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IAnalysisPersistenceService
{
    Task<AnalysisPersistenceResult> PersistLatestAsync(CancellationToken cancellationToken = default);
}
