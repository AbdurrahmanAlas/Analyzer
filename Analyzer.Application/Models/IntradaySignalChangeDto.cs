namespace Analyzer.Application.Models;

public sealed class IntradaySignalChangeDto
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public DateTime ChangedAt { get; set; }

    public string PreviousRecommendation { get; set; } = string.Empty;

    public string NewRecommendation { get; set; } = string.Empty;

    public string PreviousRecommendationText { get; set; } = string.Empty;

    public string NewRecommendationText { get; set; } = string.Empty;

    public int PreviousScore { get; set; }

    public int NewScore { get; set; }

    public decimal ClosePrice { get; set; }
}
