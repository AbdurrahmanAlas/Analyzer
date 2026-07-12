using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Application.Services;
using Analyzer.Domain.Enums;
using Analyzer.Infrastructure.MarketData;

var http = new HttpClient { BaseAddress = new Uri("https://www.isyatirim.com.tr/"), Timeout = TimeSpan.FromSeconds(30) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
IMarketDataProvider market = new IsYatirimMarketDataProvider(http);
IBacktestService backtest = new BacktestService(market, new NullCompliance());

foreach (var (h, min, label) in new[] {
    (10, 85, "10g>=85"),
    (10, 92, "10g>=92 Strong"),
    (20, 85, "20g>=85"),
    (10, 85, "10g>=85") })
{
    var dash = await backtest.RunAsync(h, min, false);
    Console.WriteLine($"{label} h={h} min={min} sig={dash.TotalSignals} win={dash.SuccessRatePercent:N1}% avg={dash.AverageReturnPercent:N2}% best={dash.BestReturnPercent:N2}%");
}

sealed class NullCompliance : IParticipationComplianceProvider
{
    public ParticipationComplianceProfile GetBySymbol(string symbol)
        => new() { Symbol = symbol, Status = ParticipationComplianceStatus.Unknown };
}
