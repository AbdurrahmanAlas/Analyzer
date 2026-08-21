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
    public const decimal TargetMovePercent10 = 10m;
    public const decimal TargetMovePercent2 = 1m;
    public const decimal MinHistoricalHitRatePercent = ValidatedSignalGate.MinimumHitRatePercent;
    public const decimal MinHistoricalHitRatePercentMild = ValidatedSignalGate.MinimumHitRatePercent;
    public const int MinHistoricalSamples = ValidatedSignalGate.MinimumSamples;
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

    public static SurgeResult Evaluate10(IReadOnlyList<StockPrice> prices) =>
        Evaluate(prices, TargetMovePercent10);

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
        var hitRate = samples == 0 ? 0m : Math.Round(100m * hits / samples, 1);
        var reasons = BuildReasons(prices, signalIndex);
        var evidence = ValidatedSignalGate.Evaluate(hitRate, samples);
        var confidence = Math.Clamp(
            (int)Math.Round(evidence.WilsonLowerBoundPercent + (evidence.IsStrong ? 15m : 10m)),
            25,
            90);

        reasons.Insert(0,
            samples > 0
                ? $"Geçmiş isabet %{hitRate:N0} ({hits}/{samples}) — ertesi gün ≥+%{targetMovePercent:N0}."
                : $"Kurulum geçti · ertesi gün ≥+%{targetMovePercent:N0} (örnek sınırlı).");

        if (!evidence.IsVerified)
        {
            reasons.Insert(0, evidence.Summary);
            return new SurgeResult(
                false,
                confidence,
                hitRate,
                samples,
                targetMovePercent,
                $"Teknik kurulum var fakat geçmiş doğrulama yetersiz: %{hitRate:N0} ({samples} örnek).",
                reasons.Take(5).ToList());
        }

        return new SurgeResult(
            true,
            confidence,
            hitRate,
            samples,
            targetMovePercent,
            $"Ertesi gün ≥+%{targetMovePercent:N0} adayı · güven ~%{confidence}"
            + (hitRate > 0 ? $" (geçmiş %{hitRate:N0})" : "") + ".",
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
        if (bar.Close <= 0)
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

        var minDay = isAggressive ? 0.4m : -0.5m;
        var maxDay = isAggressive ? 6.5m : 4.8m;
        if (dayPct < minDay || dayPct > maxDay)
        {
            return false;
        }

        var range = bar.High - bar.Low;
        var rangePos = range > 0 ? (bar.Close - bar.Low) / range : 0.55m;
        if (rangePos < (isAggressive ? 0.40m : 0.30m))
        {
            return false;
        }

        var fadeFromHigh = bar.High > 0
            ? ((bar.High - bar.Close) / bar.High) * 100m
            : 0m;
        if (fadeFromHigh > (isAggressive ? 4.5m : 5.5m))
        {
            return false;
        }

        var volumeChange = VolumeChangeAt(prices, index, 10);
        if (volumeChange < (isAggressive ? -5m : -20m))
        {
            return false;
        }

        var rsi = RsiWilder(closes, 14);
        var rsiLo = isAggressive ? 38m : 32m;
        var rsiHi = isAggressive ? 80m : 78m;
        if (rsi < rsiLo || rsi > rsiHi)
        {
            return false;
        }

        var ema10 = Ema(closes, 10);
        var ema20 = Ema(closes, 20);
        var ema50 = Ema(closes, 50);
        if (bar.Close < ema20 * 0.96m || ema10 < ema20 * 0.95m)
        {
            return false;
        }

        if (!isAggressive && bar.Close < ema50 * 0.90m)
        {
            return false;
        }

        var (macd, macdSignal) = Macd(closes);
        if (macd + Math.Abs(macdSignal) * 0.08m + 0.02m < macdSignal)
        {
            return false;
        }

        var prevDayPct = index >= 2 && prices[index - 2].Close > 0
            ? ((prevClose - prices[index - 2].Close) / prices[index - 2].Close) * 100m
            : 0m;
        if (prevDayPct > (isAggressive ? 9m : 8m))
        {
            return false;
        }

        var fiveDay = Performance(closes, 5);
        if (fiveDay < -6m || fiveDay > (isAggressive ? 25m : 22m))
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
