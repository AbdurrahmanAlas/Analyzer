using Analyzer.Domain.Enums;

namespace Analyzer.Application.Models;

public sealed class ParticipationComplianceProfile
{
    public string Symbol { get; set; } = string.Empty;

    public ParticipationComplianceStatus Status { get; set; }

    public decimal? PurificationRatePercent { get; set; }

    public string SourceName { get; set; } = string.Empty;

    public DateTime? SourceDate { get; set; }

    public string Note { get; set; } = string.Empty;

    public bool IsCompliant => Status == ParticipationComplianceStatus.Compliant;
}
