namespace Analyzer.Domain.Entities;

public class IntradaySignalState
{
    public int Id { get; set; }

    public string Symbol { get; set; } = string.Empty;

    public DateTime SessionDate { get; set; }

    public string Recommendation { get; set; } = string.Empty;

    public int Score { get; set; }

    public decimal ClosePrice { get; set; }

    public DateTime UpdatedAt { get; set; }
}
