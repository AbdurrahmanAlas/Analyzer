namespace Analyzer.Application.Models;

public sealed class InstantQuoteResponse
{
    public string Symbol { get; set; } = string.Empty;

    public decimal Close { get; set; }

    public decimal PreviousClose { get; set; }

    public decimal SessionOpen { get; set; }

    public long SessionVolume { get; set; }

    public decimal? SessionDayChangePercent { get; set; }

    public DateTime FetchedAt { get; set; }

    public string Source { get; set; } = string.Empty;
}
