using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Enums;

namespace Analyzer.Services;

public sealed class ConfiguredParticipationComplianceProvider : IParticipationComplianceProvider
{
    private readonly IConfiguration _configuration;

    public ConfiguredParticipationComplianceProvider(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public ParticipationComplianceProfile GetBySymbol(string symbol)
    {
        var normalizedSymbol = symbol.ToUpperInvariant();
        var section = _configuration.GetSection($"ParticipationCompliance:Profiles:{normalizedSymbol}");
        var sourceName = _configuration["ParticipationCompliance:SourceName"] ??
            "Manuel Katılım Uygunluk Listesi";
        var sourceDate = DateTime.TryParse(
            _configuration["ParticipationCompliance:SourceDate"],
            out var parsedSourceDate)
            ? parsedSourceDate
            : (DateTime?)null;

        if (!section.Exists())
        {
            return new ParticipationComplianceProfile
            {
                Symbol = normalizedSymbol,
                Status = ParticipationComplianceStatus.Unknown,
                SourceName = sourceName,
                SourceDate = sourceDate,
                Note = "Bu hisse için resmi katılım uygunluk profili girilmemiş."
            };
        }

        var statusText = section["Status"];
        var status = Enum.TryParse<ParticipationComplianceStatus>(
            statusText,
            ignoreCase: true,
            out var parsedStatus)
            ? parsedStatus
            : ParticipationComplianceStatus.Unknown;
        var purificationRate = decimal.TryParse(section["PurificationRatePercent"], out var parsedRate)
            ? parsedRate
            : (decimal?)null;

        return new ParticipationComplianceProfile
        {
            Symbol = normalizedSymbol,
            Status = status,
            PurificationRatePercent = purificationRate,
            SourceName = section["SourceName"] ?? sourceName,
            SourceDate = DateTime.TryParse(section["SourceDate"], out var profileDate)
                ? profileDate
                : sourceDate,
            Note = section["Note"] ?? string.Empty
        };
    }
}
