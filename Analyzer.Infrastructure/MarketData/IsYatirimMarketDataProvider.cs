using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Analyzer.Application.Interfaces;
using Analyzer.Application.MarketData;
using Analyzer.Application.Models;
using Analyzer.Domain.Entities;

namespace Analyzer.Infrastructure.MarketData;

public sealed class IsYatirimMarketDataProvider : IMarketDataProvider
{
    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");
    private readonly HttpClient _httpClient;

    public IsYatirimMarketDataProvider(HttpClient httpClient)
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
        try
        {
            var endDate = DateTime.Today;
            // 160 islem gunu icin ~1.5x takvim gunu yeterli; daha az veri = daha hizli cevap.
            var startDate = endDate.AddDays(-(int)(tradingDays * 1.55) - 20);
            var url =
                $"_layouts/15/Isyatirim.Website/Common/Data.aspx/HisseTekil?" +
                $"hisse={Uri.EscapeDataString(stock.Symbol)}" +
                $"&startdate={startDate:dd-MM-yyyy}" +
                $"&enddate={endDate:dd-MM-yyyy}";

            var httpResponse = await _httpClient.GetAsync(url, cancellationToken);

            if (!httpResponse.IsSuccessStatusCode)
            {
                return Array.Empty<StockPrice>();
            }

            var response = await httpResponse.Content.ReadFromJsonAsync<IsYatirimResponse>(cancellationToken);

            if (response?.Value is null || response.Value.Count == 0)
            {
                return Array.Empty<StockPrice>();
            }

            var stockEntity = new Stock
            {
                Id = BistTrackedStocks.GetStockId(stock.Symbol),
                Symbol = stock.Symbol,
                Name = stock.Name
            };

            var prices = response.Value
                .Select(row => MapRow(stockEntity, row))
                .Where(x => x is not null)
                .Cast<StockPrice>()
                .OrderBy(x => x.Date)
                .TakeLast(tradingDays)
                .ToList();

            return prices;
        }
        catch (Exception)
        {
            return Array.Empty<StockPrice>();
        }
    }

    private static StockPrice? MapRow(Stock stockEntity, IsYatirimPriceRow row)
    {
        if (!DateTime.TryParseExact(
                row.DateText,
                "dd-MM-yyyy",
                TurkishCulture,
                DateTimeStyles.None,
                out var date))
        {
            return null;
        }

        if (!row.Close.HasValue || !row.High.HasValue || !row.Low.HasValue)
        {
            return null;
        }

        var close = Convert.ToDecimal(row.Close.Value);
        var high = Convert.ToDecimal(row.High.Value);
        var low = Convert.ToDecimal(row.Low.Value);
        var open = row.Open.HasValue
            ? Convert.ToDecimal(row.Open.Value)
            : close;
        var volume = row.Volume.HasValue
            ? (long)Math.Round(row.Volume.Value)
            : 0L;

        return new StockPrice
        {
            StockId = stockEntity.Id,
            Stock = stockEntity,
            Date = date,
            Open = Math.Round(open, 2),
            High = Math.Round(high, 2),
            Low = Math.Round(low, 2),
            Close = Math.Round(close, 2),
            Volume = volume
        };
    }

    private sealed class IsYatirimResponse
    {
        [JsonPropertyName("value")]
        public List<IsYatirimPriceRow>? Value { get; set; }
    }

    private sealed class IsYatirimPriceRow
    {
        [JsonPropertyName("HGDG_TARIH")]
        public string DateText { get; set; } = string.Empty;

        [JsonPropertyName("HG_KAPANIS")]
        public double? Close { get; set; }

        [JsonPropertyName("HG_MAX")]
        public double? High { get; set; }

        [JsonPropertyName("HG_MIN")]
        public double? Low { get; set; }

        [JsonPropertyName("HG_AOF")]
        public double? Open { get; set; }

        [JsonPropertyName("HG_HACIM")]
        public double? Volume { get; set; }
    }
}
