namespace Analyzer.Domain.Entities;

public class Signal
{
    public int Id { get; set; }

    public int StockId { get; set; }

    public DateTime SignalDate { get; set; }

    public string SignalType { get; set; } = string.Empty;

    public int Score { get; set; }

    public Stock Stock { get; set; } = null!;
}