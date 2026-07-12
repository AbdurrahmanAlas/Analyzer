using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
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
        return await _context.Stocks
            .OrderBy(x => x.Symbol)
            .ToListAsync();
    }

    public async Task<Stock> UpsertStockAsync(BistStockDefinition stockDefinition)
    {
        var stock = await _context.Stocks
            .FirstOrDefaultAsync(x => x.Symbol == stockDefinition.Symbol);

        if (stock is null)
        {
            stock = new Stock
            {
                Symbol = stockDefinition.Symbol,
                Name = stockDefinition.Name
            };

            await _context.Stocks.AddAsync(stock);
            await _context.SaveChangesAsync();

            return stock;
        }

        if (stock.Name != stockDefinition.Name)
        {
            stock.Name = stockDefinition.Name;
            await _context.SaveChangesAsync();
        }

        return stock;
    }

    public async Task<int> UpsertPricesAsync(int stockId, IReadOnlyList<StockPrice> prices)
    {
        if (prices.Count == 0)
        {
            return 0;
        }

        var dates = prices
            .Select(x => x.Date.Date)
            .Distinct()
            .ToList();
        var existingPrices = await _context.StockPrices
            .Where(x => x.StockId == stockId && dates.Contains(x.Date))
            .ToDictionaryAsync(x => x.Date.Date);
        var changedCount = 0;

        foreach (var price in prices)
        {
            var date = price.Date.Date;

            if (existingPrices.TryGetValue(date, out var existingPrice))
            {
                existingPrice.Open = price.Open;
                existingPrice.High = price.High;
                existingPrice.Low = price.Low;
                existingPrice.Close = price.Close;
                existingPrice.Volume = price.Volume;
                changedCount++;
                continue;
            }

            await _context.StockPrices.AddAsync(new StockPrice
            {
                StockId = stockId,
                Date = date,
                Open = price.Open,
                High = price.High,
                Low = price.Low,
                Close = price.Close,
                Volume = price.Volume
            });
            changedCount++;
        }

        await _context.SaveChangesAsync();
        return changedCount;
    }

    public async Task<List<Signal>> GetRecentSignalsAsync(int count)
    {
        return await _context.Signals
            .Include(x => x.Stock)
            .OrderByDescending(x => x.SignalDate)
            .ThenByDescending(x => x.Score)
            .Take(count)
            .ToListAsync();
    }

    public async Task UpsertAnalysisAsync(StockAnalysis analysis)
    {
        var analysisDate = analysis.AnalysisDate.Date;
        var existingAnalysis = await _context.StockAnalyses
            .FirstOrDefaultAsync(x => x.StockId == analysis.StockId && x.AnalysisDate == analysisDate);

        if (existingAnalysis is null)
        {
            analysis.AnalysisDate = analysisDate;
            await _context.StockAnalyses.AddAsync(analysis);
            await _context.SaveChangesAsync();
            return;
        }

        existingAnalysis.Rsi = analysis.Rsi;
        existingAnalysis.Macd = analysis.Macd;
        existingAnalysis.Ema50 = analysis.Ema50;
        existingAnalysis.Ema200 = analysis.Ema200;
        existingAnalysis.Score = analysis.Score;

        await _context.SaveChangesAsync();
    }

    public async Task UpsertSignalAsync(Signal signal)
    {
        var signalDate = signal.SignalDate.Date;
        var existingSignal = await _context.Signals
            .FirstOrDefaultAsync(x => x.StockId == signal.StockId && x.SignalDate == signalDate);

        if (existingSignal is null)
        {
            signal.SignalDate = signalDate;
            await _context.Signals.AddAsync(signal);
            await _context.SaveChangesAsync();
            return;
        }

        existingSignal.SignalType = signal.SignalType;
        existingSignal.Score = signal.Score;

        await _context.SaveChangesAsync();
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