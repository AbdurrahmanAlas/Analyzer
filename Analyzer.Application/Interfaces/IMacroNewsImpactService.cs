using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IMacroNewsImpactService
{
    /// <param name="asOfDate">Seçilen kontrol günü — RSS tarih filtresi + senaryo metni.</param>
    Task<MacroNewsImpact> GetImpactAsync(
        CancellationToken cancellationToken = default,
        DateTime? asOfDate = null);
}
