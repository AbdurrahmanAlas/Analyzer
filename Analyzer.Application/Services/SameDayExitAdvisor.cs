using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Günlük kâr motoru: sıkı Al kurulum + bu hissede geçmiş isabet ≥%75.
/// Sabah Al → gün içinde / Sat saatinde çık.
/// </summary>
public static class SameDayExitAdvisor
{
    public const decimal MinHistoricalHitRatePercent = 75m;
    public const int MinHistoricalSamples = 8;
    public const int LookbackBars = 120;
    /// <summary>Geçmiş “isabet”: ertesi gün kapanış ≥ +%1.0</summary>
    public const decimal HitTargetPercent = 1.0m;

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

        // --- Zarar kes / çıkış ---
        var exit = TryExitAdvice(prices, pnl);
        if (exit is not null)
        {
            return exit;
        }

        var signalIndex = prices.Count - 1;
        var strong = MatchesBuySetup(prices, signalIndex, requireStrong: true);
        var buy = strong || MatchesBuySetup(prices, signalIndex, requireStrong: false);

        if (!buy)
        {
            return Build(
                SignalRecommendation.Hold,
                pnl,
                $"Günlük: net Al yok (%{pnl:N1}) → Bekle.",
                0,
                0);
        }

        // Güçlü kurulum zayıf örnekte Al’a düşmez — Bekle (kaliteyi düşürme)
        var (hits, samples) = MeasureHitRate(prices, signalIndex, requireStrong: strong);
        var hitRate = samples == 0 ? 0m : Math.Round(100m * hits / samples, 1);

        if (samples < MinHistoricalSamples)
        {
            return Build(
                SignalRecommendation.Hold,
                pnl,
                $"Kurulum var; geçmiş örnek az ({samples}/{MinHistoricalSamples}) → Bekle.",
                hitRate,
                samples);
        }

        if (hitRate < MinHistoricalHitRatePercent)
        {
            return Build(
                SignalRecommendation.Hold,
                pnl,
                $"Kurulum var; geçmiş isabet %{hitRate:N0} < %{MinHistoricalHitRatePercent:N0} → Bekle.",
                hitRate,
                samples);
        }

        if (strong)
        {
            return Build(
                SignalRecommendation.StrongBuy,
                pnl,
                $"Günlük Güçlü Al · isabet %{hitRate:N0} ({hits}/{samples}) · hedef ≥+%{HitTargetPercent:N1}.",
                hitRate,
                samples);
        }

        return Build(
            SignalRecommendation.Buy,
            pnl,
            $"Günlük Al · isabet %{hitRate:N0} ({hits}/{samples}) · hedef ≥+%{HitTargetPercent:N1}.",
            hitRate,
            samples);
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
        var ema20 = Ema(closes, 20);
        var (macd, macdSignal) = Macd(closes);
        var fiveDay = Performance(closes, 5);
        var aboveEma20 = latest.Close > ema20;
        var macdOk = macd > macdSignal;
        var bearishPressure = closeInRange <= 0.40m || fadeFromHigh >= 3m;
        var rsiOverbought = rsi > 70m;

        if (pnl <= -2.5m)
        {
            return Build(SignalRecommendation.StrongSell, pnl,
                $"Günlük: %{pnl:N1} zarar → Güçlü Sat.", 0, 0);
        }

        if (pnl <= -0.8m)
        {
            return Build(SignalRecommendation.Sell, pnl,
                $"Günlük: %{pnl:N1} eksi → Sat.", 0, 0);
        }

        if (pnl >= 1.2m && fadeFromHigh >= 2.5m && closeInRange <= 0.40m)
        {
            return Build(SignalRecommendation.Sell, pnl,
                $"Günlük: +%{pnl:N1} zirveden erime → Sat.", 0, 0);
        }

        if ((bearishPressure && !aboveEma20 && !macdOk) ||
            (rsiOverbought && bearishPressure && fiveDay > 4m))
        {
            return Build(SignalRecommendation.Sell, pnl,
                "Günlük: güç kaybı → Sat.", 0, 0);
        }

        return null;
    }

    /// <summary>
    /// Sıkı Al kurulumu — az sinyal, yüksek isabet hedefi.
    /// </summary>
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
        if (bar.Close <= 0 || bar.High <= bar.Low)
        {
            return false;
        }

        var prevClose = prices[index - 1].Close;
        if (prevClose <= 0)
        {
            return false;
        }

        var pnl = ((bar.Close - prevClose) / prevClose) * 100m;
        var rangePos = (bar.Close - bar.Low) / (bar.High - bar.Low);
        var fadeFromHigh = ((bar.High - bar.Close) / bar.High) * 100m;
        var volumeChange = VolumeChangeAt(prices, index, 10);
        var rsi = RsiWilder(closes, 14);
        var ema10 = Ema(closes, 10);
        var ema20 = Ema(closes, 20);
        var ema50 = Ema(closes, 50);
        var (macd, macdSignal) = Macd(closes);
        var fiveDay = Performance(closes, 5);

        // Trend: EMA10 > EMA20 ≥ EMA50, kapanış EMA20 üstü
        if (bar.Close <= ema20 || ema10 < ema20 || ema20 < ema50)
        {
            return false;
        }

        // MACD histogram pozitif + sinyal üstü
        if (macd <= macdSignal || macd <= 0m)
        {
            return false;
        }

        // RSI ideal giriş (aşırı alım yok)
        if (rsi < 48m || rsi > 58m)
        {
            return false;
        }

        // Günlük hareket kontrollü
        if (pnl < 0.05m || pnl > 2.5m)
        {
            return false;
        }

        if (fiveDay < 0.5m || fiveDay > 10m)
        {
            return false;
        }

        // Hacim teyidi
        if (volumeChange < 10m)
        {
            return false;
        }

        // Kapanış gücü
        if (rangePos < 0.58m || fadeFromHigh > 2.0m)
        {
            return false;
        }

        if (requireStrong)
        {
            if (volumeChange < 25m || pnl < 0.25m || rsi < 50m || rsi > 56m || rangePos < 0.65m)
            {
                return false;
            }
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
        var start = Math.Max(40, signalIndexExclusive - LookbackBars);

        for (var i = start; i < signalIndexExclusive; i++)
        {
            if (i + 1 >= prices.Count)
            {
                break;
            }

            if (!MatchesBuySetup(prices, i, requireStrong))
            {
                // Güçlü ölçümde: en azından normal Al kurulumu da örnek sayılabilir değil —
                // sadece strong/buy ayrımı için requireStrong kullan.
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

    private static Advice Build(
        SignalRecommendation rec,
        decimal pnl,
        string summary,
        decimal hitRate,
        int samples)
    {
        var label = rec switch
        {
            SignalRecommendation.StrongBuy => "Güçlü Al",
            SignalRecommendation.Buy => "Al",
            SignalRecommendation.StrongSell => "Güçlü Sat",
            SignalRecommendation.Sell => "Sat",
            _ => "Bekle"
        };
        return new Advice(rec, label, pnl, summary, hitRate, samples);
    }

    private static decimal Performance(IReadOnlyList<decimal> closes, int days)
    {
        if (closes.Count <= days) return 0;
        var start = closes[closes.Count - 1 - days];
        var end = closes[^1];
        return start == 0 ? 0 : ((end - start) / start) * 100;
    }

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
        return avg == 0 ? 0 : ((latest - avg) / avg) * 100;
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
