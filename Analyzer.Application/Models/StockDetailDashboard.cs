using Analyzer.Domain.Entities;

namespace Analyzer.Application.Models;

public sealed class StockDetailDashboard
{
    public string Symbol { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Sector { get; set; } = string.Empty;

    public DateTime LatestDate { get; set; }

    public decimal LatestOpen { get; set; }

    public decimal LatestHigh { get; set; }

    public decimal LatestLow { get; set; }

    public decimal LatestClose { get; set; }

    public decimal PreviousClose { get; set; }

    public decimal PeriodHigh { get; set; }

    public decimal PeriodLow { get; set; }

    public decimal MonthlyPerformancePercent { get; set; }

    public decimal AverageVolume { get; set; }

    public ParticipationComplianceProfile ParticipationCompliance { get; set; } = new();

    public IReadOnlyList<StockPriceChartPoint> ChartPoints { get; set; } =
        Array.Empty<StockPriceChartPoint>();

    public IReadOnlyList<StockPrice> RecentPrices { get; set; } = Array.Empty<StockPrice>();
}
