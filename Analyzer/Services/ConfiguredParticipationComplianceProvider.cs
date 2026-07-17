using Analyzer.Application.Interfaces;
using Analyzer.Application.MarketData;
using Analyzer.Application.Models;
using Analyzer.Domain.Enums;

namespace Analyzer.Services;

/// <summary>
/// Katılım uygunluk: birincil kaynak BIST XKTUM katalogu.
/// appsettings yalnızca arındırma oranı / özel not için kullanılır; Status katalogdan gelir.
/// </summary>
public sealed class ConfiguredParticipationComplianceProvider : IParticipationComplianceProvider
{
    private readonly IConfiguration _configuration;

    public ConfiguredParticipationComplianceProvider(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public ParticipationComplianceProfile GetBySymbol(string symbol)
    {
        var normalizedSymbol = symbol.Trim().ToUpperInvariant();
        var section = _configuration.GetSection($"ParticipationCompliance:Profiles:{normalizedSymbol}");
        var status = BistParticipationComplianceCatalog.GetStatus(normalizedSymbol);
        var sourceName = _configuration["ParticipationCompliance:SourceName"]
            ?? BistParticipationComplianceCatalog.SourceName;
        var sourceDate = DateTime.TryParse(
            _configuration["ParticipationCompliance:SourceDate"],
            out var parsedSourceDate)
            ? parsedSourceDate
            : BistParticipationComplianceCatalog.PeriodStart.ToDateTime(TimeOnly.MinValue);

        decimal? purificationRate = null;
        if (decimal.TryParse(section["PurificationRatePercent"], out var parsedRate))
        {
            purificationRate = parsedRate;
        }

        var note = section["Note"];
        if (string.IsNullOrWhiteSpace(note))
        {
            note = BistParticipationComplianceCatalog.GetDefaultNote(normalizedSymbol, status);
        }

        return new ParticipationComplianceProfile
        {
            Symbol = normalizedSymbol,
            Status = status,
            PurificationRatePercent = purificationRate,
            SourceName = section["SourceName"] ?? sourceName,
            SourceDate = DateTime.TryParse(section["SourceDate"], out var profileDate)
                ? profileDate
                : sourceDate,
            Note = note
        };
    }
}
