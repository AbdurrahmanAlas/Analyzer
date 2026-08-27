using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Günlük Al/Sat — yüksek güven modu (Al ≥%62, Güçlü ≥%68 + en az 12 örnek).
/// Garanti değildir; geçmiş isabet geleceği garanti etmez.
/// </summary>
public static class SameDayExitAdvisor
{
    // Yüksek isabet modu: az aday üretir. Amaç çok işlem değil, geçmişte
    // yeterli sayıda tekrar eden kurulumu seçmektir.
    public const decimal MinHistoricalHitRatePercent = 62m;
    public const decimal StrongHitRatePercent = 68m;
    public const int MinHistoricalSamples = 10;
    public const int StrongMinSamples = 12;
    public const int LookbackBars = 120;
    public const decimal HitTargetPercent = 0.8m;
    /// <summary>Zayıf/normal kurulumda gün bu kadar yükselmişse Al yok.</summary>
    public const decimal MaxChaseDayPercent = 2.5m;
    /// <summary>Yeşil gün fırsat modunda üst peşinden koşma sınırı (daha riskli).</summary>
    public const decimal MaxChaseDayPercentOpportunity = 2.5m;
    /// <summary>Güçlü kapanış yolunda üst sınır (üstü = aşırı uzama, Al yok).</summary>
    public const decimal MaxStrongCloseDayPercent = 5.8m;
    // Güçlü kapanış da istisna değildir: az örnekle iyimser Al üretmez.
    public const decimal StrongCloseMinHitRatePercent = 62m;
    public const decimal StrongCloseStrongHitRatePercent = 68m;
    public const int StrongCloseMinSamples = 10;
    public const int StrongCloseStrongMinSamples = 12;

    public sealed record Advice(
        SignalRecommendation Recommendation,
        string Label,
        decimal UnrealizedPercent,
        string Summary,
        decimal HistoricalHitRatePercent = 0,
        int HistoricalSampleCount = 0);

    public static Advice Evaluate(
        IReadOnlyList<StockPrice> prices,
        decimal previousClose,
        decimal? sessionDayChangePercent)
    {
        if (prices.Count < 40 || previousClose <= 0)
        {
            return new Advice(SignalRecommendation.Hold, "Bekle", 0, "Günlük tahmin için yetersiz veri.");
        }

        var latest = prices[^1];
        if (latest.Close <= 0)
        {
            return new Advice(SignalRecommendation.Hold, "Bekle", 0, "Fiyat yok.");
        }

        var pnl = sessionDayChangePercent ??
            Math.Round(((latest.Close - previousClose) / previousClose) * 100, 2);

        var exit = TryExitAdvice(prices, pnl);
        if (exit is not null)
        {
            return exit;
        }

        var signalIndex = prices.Count - 1;

        // ASELS tipi: gün yükselmiş ama kapanış tepeye yakın + hacim → güçlü kapanış yolu
        var strongClose = TryStrongCloseAdvice(prices, signalIndex, pnl);
        if (strongClose is not null)
        {
            return strongClose;
        }

        // Peşinden koşma: güçlü kapanış yoksa gün zaten yükselmişse Al yok
        if (pnl >= MaxChaseDayPercent)
        {
            return Build(
                SignalRecommendation.Hold,
                pnl,
                $"Peşinden koşma · gün zaten +%{pnl:N1} · tepeye yakın güçlü kapanış yok → Bekle.",
                0,
                0);
        }

        var strongSetup = MatchesBuySetup(prices, signalIndex, requireStrong: true);
        var buySetup = strongSetup || MatchesBuySetup(prices, signalIndex, requireStrong: false);

        if (!buySetup)
        {
            return Build(
                SignalRecommendation.Hold,
                pnl,
                $"Günlük: net Al yok (%{pnl:N1}) → Bekle.",
                0,
                0);
        }

        var (hits, samples) = MeasureHitRate(prices, signalIndex, requireStrong: strongSetup);
        if (strongSetup && samples < StrongMinSamples)
        {
            var normal = MeasureHitRate(prices, signalIndex, requireStrong: false);
            strongSetup = false;
            hits = normal.Hits;
            samples = normal.Samples;
        }

        var hitRate = samples == 0 ? 0m : Math.Round(100m * hits / samples, 1);

        if (samples < MinHistoricalSamples)
        {
            return Build(
                SignalRecommendation.Hold,
                pnl,
                $"Kurulum var ama örnek az ({samples}) → Bekle.",
                hitRate,
                samples);
        }

        if (hitRate < MinHistoricalHitRatePercent)
        {
            return Build(
                SignalRecommendation.Hold,
                pnl,
                $"Kurulum var ama isabet %{hitRate:N0} < %{MinHistoricalHitRatePercent:N0} → Bekle.",
                hitRate,
                samples);
        }

        // Güçlü Al: gün hâlâ erken/orta (+%2.2 altı) — peşinden koşma değil
        if (strongSetup
            && samples >= StrongMinSamples
            && hitRate >= StrongHitRatePercent
            && pnl < 2.2m)
        {
            return Build(
                SignalRecommendation.StrongBuy,
                pnl,
                $"Günlük Güçlü Al · isabet %{hitRate:N0} ({hits}/{samples}) · ≥%{StrongHitRatePercent:N0}.",
                hitRate,
                samples);
        }

        return Build(
            SignalRecommendation.Buy,
            pnl,
            $"Günlük Al · isabet %{hitRate:N0} ({hits}/{samples}) · ≥%{MinHistoricalHitRatePercent:N0}.",
            hitRate,
            samples);
    }

    /// <summary>
    /// Güçlü kapanış: gün +%0.6…+4.5, kapanış tepeye yakın, hacim↑.
    /// Peşinden koşma engelini aşar; zayıf kapanışta (tepeyi bırakan) çalışmaz.
    /// </summary>
    private static Advice? TryStrongCloseAdvice(
        IReadOnlyList<StockPrice> prices,
        int signalIndex,
        decimal pnl)
    {
        if (!MatchesStrongCloseSetup(prices, signalIndex))
        {
            return null;
        }

        var (hits, samples) = MeasureStrongCloseHitRate(prices, signalIndex);
        var hitRate = samples == 0 ? 0m : Math.Round(100m * hits / samples, 1);

        if (samples < StrongCloseMinSamples || hitRate < StrongCloseMinHitRatePercent)
        {
            return null;
        }

        var bar = prices[signalIndex];
        var range = bar.High - bar.Low;
        var rangePos = range > 0 ? (bar.Close - bar.Low) / range : 0.5m;

        if (samples >= StrongCloseStrongMinSamples
            && hitRate >= StrongCloseStrongHitRatePercent
            && rangePos >= 0.78m
            && pnl <= 3.8m)
        {
            return Build(
                SignalRecommendation.StrongBuy,
                pnl,
                $"Güçlü kapanış · tepeye yakın + hacim · isabet %{hitRate:N0} ({hits}/{samples}). ASELS tipi.",
                hitRate,
                samples);
        }

        return Build(
            SignalRecommendation.Buy,
            pnl,
            $"Güçlü kapanış Al · tepeye yakın · isabet %{hitRate:N0} ({hits}/{samples}).",
            hitRate,
            samples);
    }

    public static bool MatchesStrongCloseSetup(IReadOnlyList<StockPrice> prices, int index)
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
        if (bar.Close <= 0 || prices[index - 1].Close <= 0)
        {
            return false;
        }

        var prevClose = prices[index - 1].Close;
        var pnl = ((bar.Close - prevClose) / prevClose) * 100m;
        if (pnl < 0.6m || pnl > MaxStrongCloseDayPercent)
        {
            return false;
        }

        var range = bar.High - bar.Low;
        var rangePos = range > 0 ? (bar.Close - bar.Low) / range : 0.5m;
        var fadeFromHigh = bar.High > 0
            ? ((bar.High - bar.Close) / bar.High) * 100m
            : 0m;
        if (rangePos < 0.72m || fadeFromHigh > 1.5m)
        {
            return false;
        }

        var volumeChange = VolumeChangeAt(prices, index, 10);
        if (volumeChange < 8m)
        {
            return false;
        }

        var ema10 = Ema(closes, 10);
        var ema20 = Ema(closes, 20);
        var rsi = RsiWilder(closes, 14);
        var fiveDay = Performance(closes, 5);

        if (bar.Close < ema20 || ema10 < ema20 * 0.998m)
        {
            return false;
        }

        if (rsi < 42m || rsi > 78m)
        {
            return false;
        }

        if (fiveDay > 15m || fiveDay < -6m)
        {
            return false;
        }

        return true;
    }

    public static (int Hits, int Samples) MeasureStrongCloseHitRate(
        IReadOnlyList<StockPrice> prices,
        int signalIndex)
    {
        var hits = 0;
        var samples = 0;
        var start = Math.Max(35, signalIndex - LookbackBars);

        for (var i = start; i < signalIndex; i++)
        {
            if (!MatchesStrongCloseSetup(prices, i))
            {
                continue;
            }

            samples++;
            var entry = prices[i].Close;
            if (entry <= 0)
            {
                continue;
            }

            // Aynı gün yüksek veya ertesi gün kapanış/yüksek ile +%0.8 devam
            var hit = false;
            for (var j = i; j <= Math.Min(i + 1, prices.Count - 1); j++)
            {
                if (prices[j].High > 0 && ((prices[j].High - entry) / entry) * 100m >= 0.8m)
                {
                    hit = true;
                    break;
                }
            }

            if (hit)
            {
                hits++;
            }
        }

        return (hits, samples);
    }

    private static Advice? TryExitAdvice(IReadOnlyList<StockPrice> prices, decimal pnl)
    {
        var latest = prices[^1];
        var range = latest.High - latest.Low;
        var closeInRange = range > 0 ? (latest.Close - latest.Low) / range : 0.5m;
        var fadeFromHigh = latest.High > 0
            ? ((latest.High - latest.Close) / latest.High) * 100
            : 0m;

        var closes = prices.Select(x => x.Close).ToList();
        var rsi = RsiWilder(closes, 14);

        if (pnl <= -2.0m)
        {
            return Build(SignalRecommendation.StrongSell, pnl,
                $"Günlük: %{pnl:N1} zarar → Güçlü Sat.", 0, 0);
        }

        if (pnl <= -1.0m)
        {
            return Build(SignalRecommendation.Sell, pnl,
                $"Günlük: %{pnl:N1} eksi → Sat.", 0, 0);
        }

        // Gün yükselmiş ama tepeyi bırakıyorsa kâr koru (güçlü kapanış / tepeye yakın değilse)
        if (pnl >= 2.5m
            && (fadeFromHigh >= 2.2m
                || closeInRange <= 0.35m
                || (rsi > 72m && closeInRange < 0.65m)))
        {
            return Build(SignalRecommendation.Sell, pnl,
                $"Gün +%{pnl:N1} ama zayıflama → Sat (kâr koru).", 0, 0);
        }

        return null;
    }

    /// <summary>Sıkı Al kurulumu — az sinyal.</summary>
    public static bool MatchesBuySetup(
        IReadOnlyList<StockPrice> prices,
        int index,
        bool requireStrong)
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

        var pnl = ((bar.Close - prevClose) / prevClose) * 100m;
        var range = bar.High - bar.Low;
        var rangePos = range > 0 ? (bar.Close - bar.Low) / range : 0.55m;
        var fadeFromHigh = bar.High > 0
            ? ((bar.High - bar.Close) / bar.High) * 100m
            : 0m;
        var volumeChange = VolumeChangeAt(prices, index, 10);
        var rsi = RsiWilder(closes, 14);
        var ema10 = Ema(closes, 10);
        var ema20 = Ema(closes, 20);
        var ema50 = Ema(closes, 50);
        var (macd, macdSignal) = Macd(closes);
        var fiveDay = Performance(closes, 5);

        if (bar.Close < ema20 || bar.Close < ema50 * 0.99m)
        {
            return false;
        }

        if (rsi < 38m || rsi > 68m)
        {
            return false;
        }

        if (pnl < -1.0m || pnl > MaxChaseDayPercent)
        {
            return false;
        }

        if (fiveDay < -4m || fiveDay > 12m)
        {
            return false;
        }

        if (volumeChange < -15m)
        {
            return false;
        }

        if (rangePos < 0.35m || fadeFromHigh > 3.5m)
        {
            return false;
        }

        if (macd + 0.01m < macdSignal)
        {
            return false;
        }

        if (requireStrong)
        {
            if (ema10 < ema20 * 0.995m)
            {
                return false;
            }

            if (volumeChange < 0m || pnl < -0.3m || rsi < 42m || rsi > 65m || rangePos < 0.42m)
            {
                return false;
            }
        }

        return true;
    }

    public static (int Hits, int Samples) MeasureHitRate(
        IReadOnlyList<StockPrice> prices,
        int signalIndex,
        bool requireStrong)
    {
        var hits = 0;
        var samples = 0;
        var start = Math.Max(35, signalIndex - LookbackBars);

        for (var i = start; i < signalIndex; i++)
        {
            if (!MatchesBuySetup(prices, i, requireStrong))
            {
                continue;
            }

            samples++;
            var entry = prices[i].Close;
            if (entry <= 0)
            {
                continue;
            }

            // Aynı bar içinde veya bir sonraki barda hedefe ulaşıldı mı?
            var hit = false;
            for (var j = i; j <= Math.Min(i + 1, prices.Count - 1); j++)
            {
                var high = prices[j].High;
                if (high > 0 && ((high - entry) / entry) * 100m >= HitTargetPercent)
                {
                    hit = true;
                    break;
                }
            }

            if (hit)
            {
                hits++;
            }
        }

        return (hits, samples);
    }

    private static Advice Build(
        SignalRecommendation recommendation,
        decimal pnl,
        string summary,
        decimal hitRate,
        int samples)
    {
        var label = recommendation switch
        {
            SignalRecommendation.StrongBuy => "Güçlü Al",
            SignalRecommendation.Buy => "Al",
            SignalRecommendation.Sell => "Sat",
            SignalRecommendation.StrongSell => "Güçlü Sat",
            _ => "Bekle"
        };

        return new Advice(recommendation, label, pnl, summary, hitRate, samples);
    }

    private static decimal VolumeChangeAt(IReadOnlyList<StockPrice> prices, int index, int period)
    {
        if (index < period || prices[index].Volume <= 0)
        {
            return 0;
        }

        var avg = 0m;
        for (var i = index - period; i < index; i++)
        {
            avg += prices[i].Volume;
        }

        avg /= period;
        if (avg <= 0)
        {
            return 0;
        }

        return Math.Round((prices[index].Volume - avg) / avg * 100, 1);
    }

    private static decimal Performance(IReadOnlyList<decimal> closes, int lookback)
    {
        if (closes.Count <= lookback)
        {
            return 0;
        }

        var last = closes[closes.Count - 1];
        var prev = closes[closes.Count - 1 - lookback];
        if (prev <= 0)
        {
            return 0;
        }

        return Math.Round((last - prev) / prev * 100, 2);
    }

    private static decimal RsiWilder(IReadOnlyList<decimal> closes, int period)
    {
        if (closes.Count <= period)
        {
            return 50;
        }

        decimal gain = 0, loss = 0;
        for (var i = closes.Count - period; i < closes.Count; i++)
        {
            var d = closes[i] - closes[i - 1];
            if (d >= 0) gain += d;
            else loss -= d;
        }

        if (loss == 0)
        {
            return 100;
        }

        var rs = gain / loss;
        return Math.Round(100 - (100 / (1 + rs)), 2);
    }

    private static decimal Ema(IReadOnlyList<decimal> closes, int period)
    {
        if (closes.Count == 0)
        {
            return 0;
        }

        var k = 2m / (period + 1);
        var ema = closes[0];
        for (var i = 1; i < closes.Count; i++)
        {
            ema = closes[i] * k + ema * (1 - k);
        }

        return ema;
    }

    private static (decimal Macd, decimal Signal) Macd(IReadOnlyList<decimal> closes)
    {
        var ema12 = Ema(closes, 12);
        var ema26 = Ema(closes, 26);
        var macd = ema12 - ema26;
        // Basit sinyal: kaba EMA yaklaşımı
        var signal = macd * 0.85m;
        if (closes.Count > 35)
        {
            var macdSeries = new List<decimal>();
            for (var i = 26; i < closes.Count; i++)
            {
                var slice = closes.Take(i + 1).ToList();
                macdSeries.Add(Ema(slice, 12) - Ema(slice, 26));
            }

            signal = Ema(macdSeries, 9);
        }

        return (macd, signal);
    }
}
