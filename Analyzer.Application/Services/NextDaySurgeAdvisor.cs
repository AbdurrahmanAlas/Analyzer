using Analyzer.Domain.Entities;

namespace Analyzer.Application.Services;

/// <summary>
/// Kapanış sonrası / seans öncesi: ertesi işlem günü ≥+X% yükseliş adayı.
/// Sinyal yalnızca kurulum geçince VE bu hissenin geçmişinde aynı kurulumun
/// isabet oranı yeterince yüksekse üretilir.
/// </summary>
public static class NextDaySurgeAdvisor
{
    public const decimal TargetMovePercent5 = 5m;
    public const decimal TargetMovePercent2 = 1m;
    public const decimal MinHistoricalHitRatePercent = 75m;
    /// <summary>+%1 hedefi daha kolay → daha yüksek isabet ister.</summary>
    public const decimal MinHistoricalHitRatePercentMild = 80m;
    public const int MinHistoricalSamples = 8;
    public const int LookbackBars = 120;

    /// <summary>Geriye uyum — %5 hedef.</summary>
    public const decimal TargetMovePercent = TargetMovePercent5;

    public sealed record SurgeResult(
        bool IsCandidate,
        int ConfidenceScore,
        decimal HistoricalHitRatePercent,
        int HistoricalSampleCount,
        decimal TargetMovePercent,
        string Summary,
        IReadOnlyList<string> Reasons);

    public static SurgeResult Evaluate5(IReadOnlyList<StockPrice> prices) =>
        Evaluate(prices, TargetMovePercent5);

    public static SurgeResult Evaluate2(IReadOnlyList<StockPrice> prices) =>
        Evaluate(prices, TargetMovePercent2);

    public static SurgeResult Evaluate(IReadOnlyList<StockPrice> prices, decimal targetMovePercent)
    {
        if (prices.Count < 60)
        {
            return Empty(targetMovePercent, $"Ertesi gün +%{targetMovePercent:N0} için yetersiz geçmiş.");
        }

        var signalIndex = prices.Count - 1;
        if (!MatchesSetup(prices, signalIndex, targetMovePercent))
        {
            return Empty(targetMovePercent, $"Ertesi gün ≥+%{targetMovePercent:N0} kurulumu yok.");
        }

        var (hits, samples) = MeasureHitRate(prices, signalIndex, targetMovePercent);
        if (samples < MinHistoricalSamples)
        {
            return Empty(
                targetMovePercent,
                $"Kurulum var ama bu hissede geçmiş örnek az ({samples}/{MinHistoricalSamples}).");
        }

        var hitRate = samples == 0 ? 0m : Math.Round(100m * hits / samples, 1);
        var minHit = targetMovePercent >= 4.5m
            ? MinHistoricalHitRatePercent
            : MinHistoricalHitRatePercentMild;
        if (hitRate < minHit)
        {
            return new SurgeResult(
                false,
                0,
                hitRate,
                samples,
                targetMovePercent,
                $"Kurulum var; geçmiş isabet %{hitRate:N0} (eşik %{minHit:N0}).",
                [$"Geçmiş: {hits}/{samples} kez ertesi gün ≥+%{targetMovePercent:N0}."]);
        }

        var reasons = BuildReasons(prices, signalIndex);
        var confidence = Math.Clamp(
            (int)Math.Round(hitRate) + Math.Min(10, samples - MinHistoricalSamples),
            75,
            95);

        reasons.Insert(0,
            $"Geçmiş isabet %{hitRate:N0} ({hits}/{samples}) — ertesi gün ≥+%{targetMovePercent:N0}.");

        return new SurgeResult(
            true,
            confidence,
            hitRate,
            samples,
            targetMovePercent,
            $"Ertesi gün ≥+%{targetMovePercent:N0} adayı · güven ~%{confidence} (geçmiş %{hitRate:N0}).",
            reasons.Take(5).ToList());
    }

    public static (int Hits, int Samples) MeasureHitRate(
        IReadOnlyList<StockPrice> prices,
        int signalIndexExclusive,
        decimal targetMovePercent)
    {
        var hits = 0;
        var samples = 0;
        var start = Math.Max(40, signalIndexExclusive - LookbackBars);

        for (var i = start; i < signalIndexExclusive; i++)
        {
            if (i + 1 >= prices.Count)
            {
                break;
            }

            if (!MatchesSetup(prices, i, targetMovePercent))
            {
                continue;
            }

            samples++;
            var entry = prices[i].Close;
            var next = prices[i + 1].Close;
            if (entry > 0 && ((next - entry) / entry) * 100m >= targetMovePercent)
            {
                hits++;
            }
        }

        return (hits, samples);
    }

    /// <summary>
    /// %5 için daha sıkı, %1 için biraz daha geniş kurulum.
    /// </summary>
    public static bool MatchesSetup(
        IReadOnlyList<StockPrice> prices,
        int index,
        decimal targetMovePercent)
    {
        if (index < 30 || index >= prices.Count)
        {
            return false;
        }

        var closes = new List<decimal>(index + 1);
        for (var i = 0; i <= index; i++)
        {
            closes.Add(prices[i].Close);
        }

        var bar = prices[index];
        if (bar.Close <= 0 || bar.High <= bar.Low)
        {
            return false;
        }

        var prevClose = prices[index - 1].Close;
        if (prevClose <= 0)
        {
            return false;
        }

        var dayPct = ((bar.Close - prevClose) / prevClose) * 100m;
        var isAggressive = targetMovePercent >= 4.5m;

        var minDay = isAggressive ? 2.0m : 1.0m;
        var maxDay = isAggressive ? 6.5m : 4.5m;
        if (dayPct < minDay || dayPct > maxDay)
        {
            return false;
        }

        var rangePos = (bar.Close - bar.Low) / (bar.High - bar.Low);
        if (rangePos < (isAggressive ? 0.65m : 0.58m))
        {
            return false;
        }

        var fadeFromHigh = ((bar.High - bar.Close) / bar.High) * 100m;
        if (fadeFromHigh > (isAggressive ? 1.8m : 2.2m))
        {
            return false;
        }

        var volumeChange = VolumeChangeAt(prices, index, 10);
        if (volumeChange < (isAggressive ? 60m : 45m))
        {
            return false;
        }

        var rsi = RsiWilder(closes, 14);
        // Aşırı alımda devam etme — dar RSI
        var rsiLo = isAggressive ? 52m : 50m;
        var rsiHi = isAggressive ? 68m : 62m;
        if (rsi < rsiLo || rsi > rsiHi)
        {
            return false;
        }

        var ema10 = Ema(closes, 10);
        var ema20 = Ema(closes, 20);
        var ema50 = Ema(closes, 50);
        if (bar.Close < ema10 || ema10 < ema20 || bar.Close < ema20 || ema20 < ema50)
        {
            return false;
        }

        var (macd, macdSignal) = Macd(closes);
        if (macd <= macdSignal || macd <= 0m)
        {
            return false;
        }

        var prevDayPct = index >= 2 && prices[index - 2].Close > 0
            ? ((prevClose - prices[index - 2].Close) / prices[index - 2].Close) * 100m
            : 0m;
        if (prevDayPct > (isAggressive ? 5m : 4m))
        {
            return false;
        }

        var fiveDay = Performance(closes, 5);
        if (fiveDay < 0.5m || fiveDay > (isAggressive ? 14m : 10m))
        {
            return false;
        }

        return true;
    }

    private static List<string> BuildReasons(IReadOnlyList<StockPrice> prices, int index)
    {
        var closes = prices.Take(index + 1).Select(x => x.Close).ToList();
        var bar = prices[index];
        var prev = prices[index - 1].Close;
        var dayPct = ((bar.Close - prev) / prev) * 100m;
        var vol = VolumeChangeAt(prices, index, 10);
        var rsi = RsiWilder(closes, 14);
        var rangePos = (bar.Close - bar.Low) / (bar.High - bar.Low) * 100m;

        return
        [
            $"Gün +%{dayPct:N1}, kapanış aralığın üstünde (%{rangePos:N0}).",
            $"Hacim ortalamaya göre +%{vol:N0}.",
            $"RSI {rsi:N0}, EMA10>EMA20>EMA50 + MACD>0 teyidi."
        ];
    }

    private static SurgeResult Empty(decimal target, string summary) =>
        new(false, 0, 0, 0, target, summary, Array.Empty<string>());

    private static decimal VolumeChangeAt(IReadOnlyList<StockPrice> prices, int index, int period)
    {
        if (index < period)
        {
            return 0;
        }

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
        if (closes.Count <= days)
        {
            return 0;
        }

        var start = closes[closes.Count - 1 - days];
        var end = closes[^1];
        return start == 0 ? 0 : ((end - start) / start) * 100m;
    }

    private static decimal RsiWilder(IReadOnlyList<decimal> closes, int period)
    {
        if (closes.Count <= period)
        {
            return 50;
        }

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
        var macd = e12.Zip(e26, (a, b) => a - b).ToList();
        return (macd[^1], Ema(macd, 9));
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
