using Analyzer.Application.Interfaces;
using Analyzer.Application.Services;
using Analyzer.Infrastructure.MarketData;

var http = new HttpClient
{
    BaseAddress = new Uri("https://www.isyatirim.com.tr/"),
    Timeout = TimeSpan.FromSeconds(20)
};
http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");

IMarketDataProvider market = new IsYatirimMarketDataProvider(http);
IParticipationComplianceProvider compliance = new NullCompliance();
IBacktestService backtest = new BacktestService(market, compliance);

foreach (var minScore in new[] { 78, 80, 85, 88 })
{
    Console.WriteLine($"Running minScore={minScore} horizon=10 ...");
    var dash = await backtest.RunAsync(10, minScore, false);
    Console.WriteLine($"min={minScore} signals={dash.TotalSignals} success={dash.SuccessRatePercent:N1}% avgRet={dash.AverageReturnPercent:N2}%");
}

sealed class NullCompliance : IParticipationComplianceProvider
{
    public Analyzer.Application.Models.ParticipationComplianceProfile GetBySymbol(string symbol)
        => new() { Symbol = symbol, Status = Analyzer.Domain.Enums.ParticipationComplianceStatus.Unknown };
}
