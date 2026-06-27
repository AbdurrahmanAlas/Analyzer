
namespace Analyzer.Domain.Entities;
public class StockAnalysis
{
    public int Id { get; set; }

    public int StockId { get; set; }

    public DateTime AnalysisDate { get; set; }

    public decimal Rsi { get; set; }

    public decimal Macd { get; set; }

    public decimal Ema50 { get; set; }

    public decimal Ema200 { get; set; }

    public int Score { get; set; }

    public Stock Stock { get; set; } = null!;
}