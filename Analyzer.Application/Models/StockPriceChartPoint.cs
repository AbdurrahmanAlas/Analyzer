namespace Analyzer.Application.Models;

public sealed class StockPriceChartPoint
{
    public DateTime Date { get; set; }

    public decimal Close { get; set; }

    public decimal Ema50 { get; set; }

    public decimal Ema200 { get; set; }

    public long Volume { get; set; }
}
