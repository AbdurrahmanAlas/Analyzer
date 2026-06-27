using Analyzer.Application.Interfaces;
using Analyzer.Domain.Entities;
using Analyzer.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Analyzer.Infrastructure.Repositories;

public class StockRepository : IStockRepository
{
    private readonly AnalyzerDbContext _context;

    public StockRepository(AnalyzerDbContext context)
    {
        _context = context;
    }

    public async Task<List<Stock>> GetAllAsync()
    {
        return await _context.Stocks.ToListAsync();
    }

    public async Task AddAsync(Stock stock)
    {
        await _context.Stocks.AddAsync(stock);
    }

    public async Task SaveChangesAsync()
    {
        await _context.SaveChangesAsync();
    }
}