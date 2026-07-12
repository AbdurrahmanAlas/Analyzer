using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Application.Services;
using Analyzer.Domain.Enums;
using Analyzer.Infrastructure.MarketData;

var http = new HttpClient { BaseAddress = new Uri("https://www.isyatirim.com.tr/"), Timeout = TimeSpan.FromSeconds(25) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
IMarketDataProvider market = new IsYatirimMarketDataProvider(http);
IBacktestService backtest = new BacktestService(market, new NullCompliance());

Console.WriteLine("Quality@3d horizon=3 minScore=85 ...");
var dash = await backtest.RunAsync(3, 85, false);
Console.WriteLine($"signals={dash.TotalSignals} success={dash.SuccessRatePercent:N1}% avgRet={dash.AverageReturnPercent:N2}%");

Console.WriteLine("Quality@3d horizon=3 minScore=88 ...");
var dash2 = await backtest.RunAsync(3, 88, false);
Console.WriteLine($"signals={dash2.TotalSignals} success={dash2.SuccessRatePercent:N1}% avgRet={dash2.AverageReturnPercent:N2}%");

sealed class NullCompliance : IParticipationComplianceProvider
{
    public ParticipationComplianceProfile GetBySymbol(string symbol)
        => new() { Symbol = symbol, Status = ParticipationComplianceStatus.Unknown };
}
