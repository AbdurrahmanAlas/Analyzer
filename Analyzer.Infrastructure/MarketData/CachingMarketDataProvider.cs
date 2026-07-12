using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Entities;
using Microsoft.Extensions.Caching.Memory;

namespace Analyzer.Infrastructure.MarketData;

/// <summary>
/// Piyasa fiyatlarini bellek onbelleginde tutar; ayni hisse tekrar cekilmez.
/// </summary>
public sealed class CachingMarketDataProvider : IMarketDataProvider
{
    private readonly IMarketDataProvider _inner;
    private readonly IMemoryCache _cache;
    private readonly TimeSpan _cacheDuration;

    public CachingMarketDataProvider(
        IMarketDataProvider inner,
        IMemoryCache cache,
        TimeSpan? cacheDuration = null)
    {
        _inner = inner;
        _cache = cache;
        _cacheDuration = cacheDuration ?? TimeSpan.FromMinutes(3);
    }

    public Task<IReadOnlyList<BistStockDefinition>> GetTrackedStocksAsync(
        CancellationToken cancellationToken = default)
    {
        return _inner.GetTrackedStocksAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<StockPrice>> GetHistoricalPricesAsync(
        BistStockDefinition stock,
        int tradingDays,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"prices:{stock.Symbol}:{tradingDays}";

        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<StockPrice>? cached) &&
            cached is not null &&
            cached.Count > 0)
        {
            return cached;
        }

        var prices = await _inner.GetHistoricalPricesAsync(stock, tradingDays, cancellationToken);

        if (prices.Count > 0)
        {
            _cache.Set(cacheKey, prices, _cacheDuration);
        }

        return prices;
    }
}
