using Analyzer.Domain.Entities;

namespace Analyzer.Application.Interfaces;

public interface IStockRepository
{
    Task<List<Stock>> GetAllAsync();

    Task AddAsync(Stock stock);

    Task SaveChangesAsync();
}