using Analyzer.Domain.Entities;

namespace Analyzer.Application.Services;

/// <summary>
/// Fırsat modu — katılım. Gevşek kurulum + momentum yolu.
/// Amaç: CWENE/GENIL/YEOTK tipi +%3–10 günleri daha sık yakalamak (yanlış Al artar).
/// </summary>
public static class OpportunityModeAdvisor
{
    public const decimal HitTargetPercent = 0.35m;
    public const decimal MinHistoricalHitRatePercent = 48m;
    public const int MinHistoricalSamples = 4;
    public const int LookbackBars = 140;

    public sealed record Result(
        bool IsCandidate,
        bool IsStrong,
        int ConfidenceScore,
        decimal HistoricalHitRatePercent,
        int HistoricalSampleCount,
        string Summary,
        IReadOnlyList<string> Reasons);

    public static Result Evaluate(IReadOnlyList<StockPrice> prices)
    {
        if (prices.Count < 40)
        {
            return Empty("Fırsat modu için yetersiz veri.");
        }

        var index = prices.Count - 1;
        var momentumStrong = MatchesMomentumSetup(prices, index, requireStrong: true);
        var trendStrong = MatchesTrendSetup(prices, index, requireStrong: true);
        var strong = momentumStrong || trendStrong;
        var ok = strong
            || MatchesMomentumSetup(prices, index, requireStrong: false)
            || MatchesTrendSetup(prices, index, requireStrong: false)
            || MatchesSoftSetup(prices, index);

        if (!ok)
        {
            return Empty("Fırsat kurulumu yok.");
        }

        // Soft-only → Al (Güçlü değil)
        if (!strong
            && !MatchesMomentumSetup(prices, index, false)
            && !MatchesTrendSetup(prices, index, false))
        {
            strong = false;
        }

        var (hits, samples) = MeasureHitRate(prices, index, requireStrong: strong);
        if (strong && samples < MinHistoricalSamples)
        {
            strong = false;
            (hits, samples) = MeasureHitRate(prices, index, requireStrong: false);
        }

        var hitRate = samples == 0 ? 0m : Math.Round(100m * hits / samples, 1);

        var confidence = Math.Clamp(
            (int)Math.Round(hitRate <= 0 ? 52 : hitRate) + (strong ? 8 : 0) + (momentumStrong ? 4 : 0)
            + Math.Min(8, Math.Max(0, samples - MinHistoricalSamples)),
            40,
            92);

        var path = momentumStrong || MatchesMomentumSetup(prices, index, false)
            ? "momentum"
            : "trend";

        var reasons = new List<string>
        {
            samples > 0
                ? $"Geçmiş isabet %{hitRate:N0} ({hits}/{samples})."
                : "Kurulum geçti · geçmiş örnek sınırlı.",
            path == "momentum" ? "Momentum yolu." : "Trend yolu.",
            strong ? "Güçlü Al." : "Al."
        };

        return new Result(
            true,
            strong,
            confidence,
            hitRate,
            samples,
            $"{(strong ? "Güçlü Al" : "Al")} · fırsat/{path} · isabet {(hitRate > 0 ? "%" + hitRate.ToString("N0") : "—")} · güven ~%{confidence}.",
            reasons);
    }

    /// <summary>Klasik gevşek trend kurulumu.</summary>
    public static bool MatchesTrendSetup(
        IReadOnlyList<StockPrice> prices,
        int index,
        bool requireStrong)
    {
        if (index < 30 || index >= prices.Count)
        {
            return false;
        }

        var closes = ClosesTo(prices, index);
        var bar = prices[index];
        if (bar.Close <= 0 || bar.High <= bar.Low)
        {
            return false;
        }

        var prev = prices[index - 1].Close;
        if (prev <= 0)
        {
            return false;
        }

        var dayPct = ((bar.Close - prev) / prev) * 100m;
        var rangePos = (bar.Close - bar.Low) / (bar.High - bar.Low);
        var fade = ((bar.High - bar.Close) / bar.High) * 100m;
        var vol = VolumeChangeAt(prices, index, 10);
        var rsi = RsiWilder(closes, 14);
        var ema10 = Ema(closes, 10);
        var ema20 = Ema(closes, 20);
        var ema50 = Ema(closes, 50);
        var (macd, macdSignal) = Macd(closes);
        var fiveDay = Performance(closes, 5);

        if (bar.Close < ema20 * 0.97m || ema10 < ema20 * 0.96m)
        {
            return false;
        }

        if (rsi < 28m || rsi > 82m)
        {
            return false;
        }

        if (dayPct < -2.0m || dayPct > 7.5m)
        {
            return false;
        }

        if (fiveDay < -6m || fiveDay > 25m)
        {
            return false;
        }

        if (vol < -25m)
        {
            return false;
        }

        if (rangePos < 0.28m || fade > 5.0m)
        {
            return false;
        }

        if (bar.Close < ema50 * 0.88m)
        {
            return false;
        }

        if (requireStrong)
        {
            if (vol < -10m || dayPct < -0.5m || rsi < 35m || rsi > 75m || rangePos < 0.38m)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Momentum / erken yükseliş — ertesi gün devam potansiyeli (CWENE tipi).
    /// Gün +%1…+%4.5, hacim artışı, kapanış güçlü.
    /// </summary>
    public static bool MatchesMomentumSetup(
        IReadOnlyList<StockPrice> prices,
        int index,
        bool requireStrong)
    {
        if (index < 25 || index >= prices.Count)
        {
            return false;
        }

        var closes = ClosesTo(prices, index);
        var bar = prices[index];
        if (bar.Close <= 0 || bar.High <= bar.Low)
        {
            return false;
        }

        var prev = prices[index - 1].Close;
        if (prev <= 0)
        {
            return false;
        }

        var dayPct = ((bar.Close - prev) / prev) * 100m;
        var rangePos = (bar.Close - bar.Low) / (bar.High - bar.Low);
        var fade = ((bar.High - bar.Close) / bar.High) * 100m;
        var vol = VolumeChangeAt(prices, index, 10);
        var rsi = RsiWilder(closes, 14);
        var ema10 = Ema(closes, 10);
        var ema20 = Ema(closes, 20);
        var fiveDay = Performance(closes, 5);
        var (macd, macdSignal) = Macd(closes);

        if (dayPct < 0.3m || dayPct > 7.5m)
        {
            return false;
        }

        if (vol < -5m)
        {
            return false;
        }

        if (rangePos < 0.40m || fade > 4.0m)
        {
            return false;
        }

        if (rsi < 35m || rsi > 82m)
        {
            return false;
        }

        if (bar.Close < ema20 * 0.98m)
        {
            return false;
        }

        if (fiveDay > 28m)
        {
            return false;
        }

        if (index >= 2 && prices[index - 2].Close > 0)
        {
            var prevDay = ((prev - prices[index - 2].Close) / prices[index - 2].Close) * 100m;
            if (prevDay > 9m)
            {
                return false;
            }
        }

        if (requireStrong)
        {
            if (vol < 5m || dayPct < 0.6m || rangePos < 0.48m || rsi > 78m)
            {
                return false;
            }
        }

        return true;
    }

    public static bool MatchesAnySetup(
        IReadOnlyList<StockPrice> prices,
        int index,
        bool requireStrong) =>
        MatchesTrendSetup(prices, index, requireStrong)
        || MatchesMomentumSetup(prices, index, requireStrong)
        || (!requireStrong && MatchesSoftSetup(prices, index));

    /// <summary>
    /// Çok gevşek yol — peşinden koşma / çöküş hariç çoğu katılım hissesini Al adayı yapar.
    /// </summary>
    public static bool MatchesSoftSetup(IReadOnlyList<StockPrice> prices, int index)
    {
        if (index < 20 || index >= prices.Count)
        {
            return false;
        }

        var closes = ClosesTo(prices, index);
        var bar = prices[index];
        if (bar.Close <= 0)
        {
            return false;
        }

        var prev = prices[index - 1].Close;
        if (prev <= 0)
        {
            return false;
        }

        var dayPct = ((bar.Close - prev) / prev) * 100m;
        if (dayPct < -1.5m || dayPct > 5.5m)
        {
            return false;
        }

        var rsi = RsiWilder(closes, 14);
        if (rsi < 32m || rsi > 78m)
        {
            return false;
        }

        var ema20 = Ema(closes, 20);
        var ema50 = Ema(closes, 50);
        if (bar.Close < ema20 * 0.96m || bar.Close < ema50 * 0.94m)
        {
            return false;
        }

        var fiveDay = Performance(closes, 5);
        if (fiveDay < -6m || fiveDay > 18m)
        {
            return false;
        }

        return true;
    }

    public static (int Hits, int Samples) MeasureHitRate(
        IReadOnlyList<StockPrice> prices,
        int signalIndexExclusive,
        bool requireStrong)
    {
        var hits = 0;
        var samples = 0;
        var start = Math.Max(35, signalIndexExclusive - LookbackBars);

        for (var i = start; i < signalIndexExclusive; i++)
        {
            if (i + 1 >= prices.Count)
            {
                break;
            }

            if (!MatchesAnySetup(prices, i, requireStrong))
            {
                continue;
            }

            samples++;
            var entry = prices[i].Close;
            var next = prices[i + 1].Close;
            if (entry > 0 && ((next - entry) / entry) * 100m >= HitTargetPercent)
            {
                hits++;
            }
        }

        return (hits, samples);
    }

    private static List<decimal> ClosesTo(IReadOnlyList<StockPrice> prices, int index)
    {
        var closes = new List<decimal>(index + 1);
        for (var i = 0; i <= index; i++)
        {
            closes.Add(prices[i].Close);
        }

        return closes;
    }

    private static Result Empty(string summary) =>
        new(false, false, 0, 0, 0, summary, Array.Empty<string>());

    private static decimal VolumeChangeAt(IReadOnlyList<StockPrice> prices, int index, int period)
    {
        if (index < period) return 0;
        var latest = prices[index].Volume;
        decimal sum = 0;
        for (var i = index - period; i < index; i++)
        {
            sum += prices[i].Volume;
        }

        var avg = sum / period;
        return avg == 0 ? 0 : ((latest - avg) / avg) * 100m;
    }

    private static decimal Performance(IReadOnlyList<decimal> closes, int days)
    {
        if (closes.Count <= days) return 0;
        var start = closes[closes.Count - 1 - days];
        var end = closes[^1];
        return start == 0 ? 0 : ((end - start) / start) * 100m;
    }

    private static decimal RsiWilder(IReadOnlyList<decimal> closes, int period)
    {
        if (closes.Count <= period) return 50;
        decimal avgGain = 0, avgLoss = 0;
        for (var i = 1; i <= period; i++)
        {
            var c = closes[i] - closes[i - 1];
            if (c >= 0) avgGain += c; else avgLoss += Math.Abs(c);
        }

        avgGain /= period;
        avgLoss /= period;
        for (var i = period + 1; i < closes.Count; i++)
        {
            var c = closes[i] - closes[i - 1];
            avgGain = ((avgGain * (period - 1)) + (c > 0 ? c : 0m)) / period;
            avgLoss = ((avgLoss * (period - 1)) + (c < 0 ? Math.Abs(c) : 0m)) / period;
        }

        if (avgLoss == 0) return 100;
        if (avgGain == 0) return 0;
        return 100 - (100 / (1 + (avgGain / avgLoss)));
    }

    private static decimal Ema(IReadOnlyList<decimal> values, int period)
    {
        if (values.Count == 0) return 0;
        var m = 2m / (period + 1);
        var ema = values.Take(Math.Min(period, values.Count)).Average();
        for (var i = period; i < values.Count; i++)
            ema = ((values[i] - ema) * m) + ema;
        return ema;
    }

    private static (decimal Macd, decimal Signal) Macd(IReadOnlyList<decimal> closes)
    {
        var e12 = EmaSeries(closes, 12);
        var e26 = EmaSeries(closes, 26);
        var macdLine = e12.Zip(e26, (a, b) => a - b).ToList();
        return (macdLine[^1], Ema(macdLine, 9));
    }

    private static IReadOnlyList<decimal> EmaSeries(IReadOnlyList<decimal> values, int period)
    {
        if (values.Count == 0) return Array.Empty<decimal>();
        var m = 2m / (period + 1);
        var ema = values[0];
        var list = new List<decimal>(values.Count);
        foreach (var v in values)
        {
            ema = ((v - ema) * m) + ema;
            list.Add(ema);
        }

        return list;
    }
}
