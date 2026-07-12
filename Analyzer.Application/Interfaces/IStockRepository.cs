using Analyzer.Domain.Entities;
using Analyzer.Application.Models;

namespace Analyzer.Application.Interfaces;

public interface IStockRepository
{
    Task<List<Stock>> GetAllAsync();

    Task<Stock> UpsertStockAsync(BistStockDefinition stockDefinition);

    Task<int> UpsertPricesAsync(int stockId, IReadOnlyList<StockPrice> prices);

    Task<List<Signal>> GetRecentSignalsAsync(int count);

    Task UpsertAnalysisAsync(StockAnalysis analysis);

    Task UpsertSignalAsync(Signal signal);

    Task AddAsync(Stock stock);

    Task SaveChangesAsync();
}