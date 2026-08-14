using Analyzer.Domain.Entities;

namespace Analyzer.Application.Services;

/// <summary>
/// Kâr zinciri: geçmişte bu hisse +%1.2 civarına geldikten sonra tipik zirve neresi,
/// o bölgeden sonra kapanışın düşme oranı nedir. Garanti değildir.
/// Günlük OHLC ile yaklaşık ölçülür (dakikalık tick yok).
/// </summary>
public static class ProfitChainAdvisor
{
    public const decimal BuyZoneMinPercent = 1.2m;
    public const int MinSamples = 8;
    public const int LookbackBars = 140;
    public const decimal MinFadeRatePercent = 55m;
    public const decimal MinTypicalPeakPercent = 2.4m;

    public sealed record Result(
        bool HasChain,
        string Zone,
        string Label,
        string Summary,
        decimal TypicalPeakPercent,
        decimal FadeAfterPeakPercent,
        int SampleCount,
        decimal RemainingToPeakPercent,
        bool SuggestSell);

    public static Result Evaluate(
        IReadOnlyList<StockPrice> prices,
        decimal previousClose,
        decimal? sessionDayChangePercent,
        bool latestBarIsToday = true)
    {
        if (prices.Count < 50 || previousClose <= 0)
        {
            return Empty();
        }

        var latest = prices[^1];
        var currentPct = sessionDayChangePercent
            ?? Math.Round(((latest.Close - previousClose) / previousClose) * 100, 2);
        // Dünkü barın High'ı bugünün zirvesi değildir — seans açıkken yanıltır.
        var highNowPct = currentPct;
        if (latestBarIsToday && latest.High > 0)
        {
            highNowPct = Math.Round(((latest.High - previousClose) / previousClose) * 100, 2);
            if (currentPct > highNowPct)
            {
                highNowPct = currentPct;
            }
        }

        var peaks = new List<decimal>();
        var fadeHits = 0;
        var fadeSamples = 0;
        var signalIndex = prices.Count - 1;
        var start = Math.Max(2, signalIndex - LookbackBars);

        for (var i = start; i < signalIndex; i++)
        {
            var prev = prices[i - 1].Close;
            var bar = prices[i];
            if (prev <= 0 || bar.High <= 0 || bar.Close <= 0)
            {
                continue;
            }

            var highPct = ((bar.High - prev) / prev) * 100m;
            if (highPct < BuyZoneMinPercent)
            {
                continue;
            }

            peaks.Add(highPct);
        }

        if (peaks.Count < MinSamples)
        {
            return Empty();
        }

        var typicalPeak = Math.Round(Percentile(peaks, 0.60m), 1);
        if (typicalPeak < MinTypicalPeakPercent)
        {
            return Empty();
        }

        var nearPeak = typicalPeak * 0.88m;
        for (var i = start; i < signalIndex; i++)
        {
            var prev = prices[i - 1].Close;
            var bar = prices[i];
            if (prev <= 0 || bar.High <= 0 || bar.Close <= 0)
            {
                continue;
            }

            var highPct = ((bar.High - prev) / prev) * 100m;
            if (highPct < nearPeak)
            {
                continue;
            }

            fadeSamples++;
            var closePct = ((bar.Close - prev) / prev) * 100m;
            if (highPct - closePct >= 1.0m)
            {
                fadeHits++;
            }
        }

        var fadeRate = fadeSamples == 0
            ? 0m
            : Math.Round(100m * fadeHits / fadeSamples, 0);
        var remaining = Math.Round(typicalPeak - currentPct, 1);

        string zone;
        if (highNowPct >= typicalPeak * 0.85m && currentPct <= highNowPct - 0.8m)
        {
            zone = "fade";
        }
        else if (currentPct >= typicalPeak - 0.15m || highNowPct >= typicalPeak)
        {
            zone = "break";
        }
        else if (currentPct >= typicalPeak - 1.0m)
        {
            zone = "near";
        }
        else
        {
            zone = "room";
        }

        var suggestSell = fadeRate >= MinFadeRatePercent
            && fadeSamples >= MinSamples
            && zone is "break" or "fade"
            && currentPct >= BuyZoneMinPercent
            && latestBarIsToday;

        string label;
        string summary;
        if (zone == "fade")
        {
            label = suggestSell
                ? $"SAT ŞİMDİ · +%{typicalPeak:N1} sonrası düşer"
                : $"Tepeyi bıraktı · zirve ~%{typicalPeak:N1}";
            summary =
                $"+%{typicalPeak:N1} sonrası genelde düşer, daha yükselmez. Geçmişte bu seviyeden sonra kapanış %{fadeRate:N0} düşmüş ({fadeSamples} gün). Garanti yok.";
        }
        else if (zone == "break")
        {
            label = suggestSell
                ? $"SAT ŞİMDİ · +%{typicalPeak:N1} sonrası düşer"
                : $"Zirve ~%{typicalPeak:N1}";
            summary =
                $"+%{typicalPeak:N1}'den sonra genelde düşer — daha yükselmez, sat. Geçmiş %{fadeRate:N0} ({fadeSamples} gün). Garanti yok.";
        }
        else if (zone == "near")
        {
            label = $"Sat yaklaşıyor · zirve +%{typicalPeak:N1}";
            summary =
                $"Zirveye az kaldı (~+%{typicalPeak:N1}). Oraya gelince sat; sonrası genelde düşer. Garanti yok.";
        }
        else
        {
            label = remaining > 0
                ? $"+%{typicalPeak:N1}'e kadar yer var"
                : $"Zirve ~%{typicalPeak:N1}";
            summary =
                remaining > 0
                    ? $"Alım sonrası +%{typicalPeak:N1}'e kadar yer olabilir (+%{remaining:N1}). Orayı geçince sat. Garanti yok."
                    : $"Tipik zirve ~%{typicalPeak:N1}. Garanti yok.";
        }

        return new Result(
            HasChain: true,
            Zone: zone,
            Label: label,
            Summary: summary,
            TypicalPeakPercent: typicalPeak,
            FadeAfterPeakPercent: fadeRate,
            SampleCount: peaks.Count,
            RemainingToPeakPercent: remaining,
            SuggestSell: suggestSell);
    }

    private static Result Empty() =>
        new(false, string.Empty, string.Empty, string.Empty, 0, 0, 0, 0, false);

    private static decimal Percentile(List<decimal> values, decimal p)
    {
        var sorted = values.OrderBy(x => x).ToList();
        if (sorted.Count == 1)
        {
            return sorted[0];
        }

        var idx = (sorted.Count - 1) * p;
        var lo = (int)Math.Floor(idx);
        var hi = (int)Math.Ceiling(idx);
        if (lo == hi)
        {
            return sorted[lo];
        }

        var w = idx - lo;
        return sorted[lo] * (1 - w) + sorted[hi] * w;
    }
}
