namespace Analyzer.Domain.Entities;

public class IntradaySignalChange
{
    public int Id { get; set; }

    public string Symbol { get; set; } = string.Empty;

    public DateTime SessionDate { get; set; }

    public DateTime ChangedAt { get; set; }

    public string PreviousRecommendation { get; set; } = string.Empty;

    public string NewRecommendation { get; set; } = string.Empty;

    public int PreviousScore { get; set; }

    public int NewScore { get; set; }

    public decimal ClosePrice { get; set; }
}
