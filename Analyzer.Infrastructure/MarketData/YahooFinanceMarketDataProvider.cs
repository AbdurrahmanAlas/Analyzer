using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Analyzer.Application.Interfaces;
using Analyzer.Application;
using Analyzer.Application.MarketData;
using Analyzer.Application.Models;
using Analyzer.Domain.Entities;

namespace Analyzer.Infrastructure.MarketData;

public sealed class YahooFinanceMarketDataProvider : IMarketDataProvider
{
    private readonly HttpClient _httpClient;

    public YahooFinanceMarketDataProvider(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public Task<IReadOnlyList<BistStockDefinition>> GetTrackedStocksAsync(
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(BistTrackedStocks.All);
    }

    public async Task<IReadOnlyList<StockPrice>> GetHistoricalPricesAsync(
        BistStockDefinition stock,
        int tradingDays,
        CancellationToken cancellationToken = default)
    {
        var range = GetRange(tradingDays);
        var yahooSymbol = Uri.EscapeDataString($"{stock.Symbol}.IS");
        var url = $"v8/finance/chart/{yahooSymbol}?range={range}&interval=1d&events=history";
        var response = await GetChartResponseWithRetryAsync(url, cancellationToken);
        var result = response?.Chart?.Result?.FirstOrDefault();

        if (result?.Timestamp is null || result.Indicators?.Quote?.FirstOrDefault() is not { } quote)
        {
            return Array.Empty<StockPrice>();
        }

        var stockEntity = new Stock
        {
            Id = BistTrackedStocks.GetStockId(stock.Symbol),
            Symbol = stock.Symbol,
            Name = stock.Name
        };
        var prices = new List<StockPrice>();

        for (var i = 0; i < result.Timestamp.Count; i++)
        {
            if (!TryGetValue(quote.Open, i, out var open) ||
                !TryGetValue(quote.High, i, out var high) ||
                !TryGetValue(quote.Low, i, out var low) ||
                !TryGetValue(quote.Close, i, out var close))
            {
                continue;
            }

            var volume = TryGetLongValue(quote.Volume, i, out var parsedVolume)
                ? parsedVolume
                : 0;
            var date = DateTimeOffset
                .FromUnixTimeSeconds(result.Timestamp[i])
                .ToLocalTime()
                .Date;

            prices.Add(new StockPrice
            {
                StockId = stockEntity.Id,
                Stock = stockEntity,
                Date = date,
                Open = Math.Round(open, 2),
                High = Math.Round(high, 2),
                Low = Math.Round(low, 2),
                Close = Math.Round(close, 2),
                Volume = volume
            });
        }

        return prices
            .OrderBy(x => x.Date)
            .TakeLast(tradingDays)
            .ToList();
    }

    /// <summary>Seans icinde guncel fiyat ve gun % (Yahoo canli).</summary>
    public async Task<(decimal Price, decimal PreviousClose, decimal Open, long Volume, decimal DayChangePercent)?> TryGetLiveSessionQuoteAsync(
        string symbol,
        CancellationToken cancellationToken = default)
    {
        var yahooSymbol = Uri.EscapeDataString($"{symbol.Trim().ToUpperInvariant()}.IS");
        var url = $"v8/finance/chart/{yahooSymbol}?range=1d&interval=1m&events=history";
        var response = await GetChartResponseWithRetryAsync(url, cancellationToken);
        var result = response?.Chart?.Result?.FirstOrDefault();
        var meta = result?.Meta;
        var quote = result?.Indicators?.Quote?.FirstOrDefault();
        var sessionOpen = meta?.RegularMarketOpen is > 0
            ? Convert.ToDecimal(meta.RegularMarketOpen.Value, CultureInfo.InvariantCulture)
            : quote?.Open?.FirstOrDefault(x => x is > 0) is double firstOpen
                ? Convert.ToDecimal(firstOpen, CultureInfo.InvariantCulture)
                : 0m;
        var sessionVolume = quote?.Volume?.Where(x => x.HasValue).Sum(x => x!.Value) ?? 0L;

        // Yahoo son işlem gününün fiyatını kapalı seans boyunca taşıyabilir.
        // Bugünkü zaman damgası yoksa bunu canlı fiyat gibi sunmak yanıltıcı olur.
        if (BistMarketHours.IsSessionOpen() && meta?.RegularMarketTime is long marketTime)
        {
            var quoteDate = TimeZoneInfo.ConvertTimeFromUtc(
                DateTimeOffset.FromUnixTimeSeconds(marketTime).UtcDateTime,
                TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time")).Date;
            if (quoteDate < BistMarketHours.GetSessionDate())
            {
                return null;
            }
        }

        if (meta?.RegularMarketPrice is > 0)
        {
            var price = Convert.ToDecimal(meta.RegularMarketPrice.Value, CultureInfo.InvariantCulture);
            var prev = meta.ChartPreviousClose ?? meta.PreviousClose ?? 0;
            if (prev <= 0 && meta.RegularMarketOpen is > 0)
            {
                prev = meta.RegularMarketOpen.Value;
            }

            if (prev > 0)
            {
                var prevDec = Convert.ToDecimal(prev, CultureInfo.InvariantCulture);
                var dayPct = Math.Round((price - prevDec) / prevDec * 100m, 2);
                return (Math.Round(price, 2), Math.Round(prevDec, 2), Math.Round(sessionOpen, 2), sessionVolume, dayPct);
            }
        }

        if (quote?.Close is null || quote.Close.Count == 0)
        {
            return null;
        }

        for (var i = quote.Close.Count - 1; i >= 0; i--)
        {
            if (quote.Close[i] is null)
            {
                continue;
            }

            var price = Convert.ToDecimal(quote.Close[i]!.Value, CultureInfo.InvariantCulture);
            decimal prevClose = 0;
            if (meta?.ChartPreviousClose is > 0)
            {
                prevClose = Convert.ToDecimal(meta.ChartPreviousClose.Value, CultureInfo.InvariantCulture);
            }
            else if (quote.Open?.FirstOrDefault(x => x is > 0) is double openVal)
            {
                prevClose = Convert.ToDecimal(openVal, CultureInfo.InvariantCulture);
            }

            if (prevClose <= 0)
            {
                return null;
            }

            var dayPct = Math.Round((price - prevClose) / prevClose * 100m, 2);
            return (Math.Round(price, 2), Math.Round(prevClose, 2), Math.Round(sessionOpen, 2), sessionVolume, dayPct);
        }

        return null;
    }

    private async Task<YahooChartResponse?> GetChartResponseWithRetryAsync(
        string url,
        CancellationToken cancellationToken)
    {
        const int maxAttempts = 3;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var httpResponse = await _httpClient.GetAsync(url, cancellationToken);

                if (httpResponse.StatusCode == HttpStatusCode.TooManyRequests && attempt < maxAttempts)
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 2), cancellationToken);
                    continue;
                }

                if (!httpResponse.IsSuccessStatusCode)
                {
                    return null;
                }

                return await httpResponse.Content.ReadFromJsonAsync<YahooChartResponse>(cancellationToken);
            }
            catch when (attempt < maxAttempts)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), cancellationToken);
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    private static string GetRange(int tradingDays)
    {
        return tradingDays switch
        {
            <= 90 => "6mo",
            <= 260 => "1y",
            <= 520 => "2y",
            <= 1300 => "5y",
            _ => "10y"
        };
    }

    private static bool TryGetValue(IReadOnlyList<double?>? values, int index, out decimal value)
    {
        value = 0;

        if (values is null || index >= values.Count || values[index] is null)
        {
            return false;
        }

        value = Convert.ToDecimal(values[index]!.Value, CultureInfo.InvariantCulture);
        return true;
    }

    private static bool TryGetLongValue(IReadOnlyList<long?>? values, int index, out long value)
    {
        value = 0;

        if (values is null || index >= values.Count || values[index] is null)
        {
            return false;
        }

        value = values[index]!.Value;
        return true;
    }

    private sealed class YahooChartResponse
    {
        [JsonPropertyName("chart")]
        public YahooChart? Chart { get; set; }
    }

    private sealed class YahooChart
    {
        [JsonPropertyName("result")]
        public List<YahooChartResult>? Result { get; set; }
    }

    private sealed class YahooChartResult
    {
        [JsonPropertyName("meta")]
        public YahooChartMeta? Meta { get; set; }

        [JsonPropertyName("timestamp")]
        public List<long>? Timestamp { get; set; }

        [JsonPropertyName("indicators")]
        public YahooIndicators? Indicators { get; set; }
    }

    private sealed class YahooChartMeta
    {
        [JsonPropertyName("regularMarketTime")]
        public long? RegularMarketTime { get; set; }

        [JsonPropertyName("regularMarketPrice")]
        public double? RegularMarketPrice { get; set; }

        [JsonPropertyName("previousClose")]
        public double? PreviousClose { get; set; }

        [JsonPropertyName("chartPreviousClose")]
        public double? ChartPreviousClose { get; set; }

        [JsonPropertyName("regularMarketOpen")]
        public double? RegularMarketOpen { get; set; }
    }

    private sealed class YahooIndicators
    {
        [JsonPropertyName("quote")]
        public List<YahooQuote>? Quote { get; set; }
    }

    private sealed class YahooQuote
    {
        [JsonPropertyName("open")]
        public List<double?>? Open { get; set; }

        [JsonPropertyName("high")]
        public List<double?>? High { get; set; }

        [JsonPropertyName("low")]
        public List<double?>? Low { get; set; }

        [JsonPropertyName("close")]
        public List<double?>? Close { get; set; }

        [JsonPropertyName("volume")]
        public List<long?>? Volume { get; set; }
    }
}
