using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IParticipationComplianceProvider
{
    ParticipationComplianceProfile GetBySymbol(string symbol);
}
