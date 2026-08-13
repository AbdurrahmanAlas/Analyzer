using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IMacroNewsImpactService
{
    Task<MacroNewsImpact> GetImpactAsync(CancellationToken cancellationToken = default);
}
