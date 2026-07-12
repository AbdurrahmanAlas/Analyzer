using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Analyzer.Application.Interfaces;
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
        [JsonPropertyName("timestamp")]
        public List<long>? Timestamp { get; set; }

        [JsonPropertyName("indicators")]
        public YahooIndicators? Indicators { get; set; }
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
