using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Entities;

namespace Analyzer.Application.Services;

public sealed class AnalysisPersistenceService : IAnalysisPersistenceService
{
    private readonly IStockAnalysisService _stockAnalysisService;
    private readonly IStockRepository _stockRepository;

    public AnalysisPersistenceService(
        IStockAnalysisService stockAnalysisService,
        IStockRepository stockRepository)
    {
        _stockAnalysisService = stockAnalysisService;
        _stockRepository = stockRepository;
    }

    public async Task<AnalysisPersistenceResult> PersistLatestAsync(
        CancellationToken cancellationToken = default)
    {
        var startedAt = DateTime.Now;
        var dashboard = await _stockAnalysisService.AnalyzeAsync(cancellationToken);
        var analysisCount = 0;
        var signalCount = 0;

        foreach (var result in dashboard.Results)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var stock = await _stockRepository.UpsertStockAsync(new BistStockDefinition(
                result.Symbol,
                result.Name,
                result.Sector));

            await _stockRepository.UpsertAnalysisAsync(new StockAnalysis
            {
                StockId = stock.Id,
                AnalysisDate = result.AnalysisDate.Date,
                Rsi = result.Rsi,
                Macd = result.Macd,
                Ema50 = result.Ema50,
                Ema200 = result.Ema200,
                Score = result.Score
            });
            analysisCount++;

            await _stockRepository.UpsertSignalAsync(new Signal
            {
                StockId = stock.Id,
                SignalDate = result.AnalysisDate.Date,
                SignalType = result.Recommendation.ToString(),
                Score = result.Score
            });
            signalCount++;
        }

        return new AnalysisPersistenceResult
        {
            StartedAt = startedAt,
            CompletedAt = DateTime.Now,
            AnalysisCount = analysisCount,
            SignalCount = signalCount
        };
    }
}
