using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Aynı işlem günü tahmin motoru (10'da al → kapanışa / öğlene sat senaryosu).
/// Her yenilemede güncel fiyat + göstergelerle kalan seansta yön tahmin eder:
/// Al/Güçlü Al = gün içinde yükseliş beklenir; Sat/Güçlü Sat = zayıflama/çıkış;
/// Tut = net yön yok.
/// </summary>
public static class SameDayExitAdvisor
{
    public sealed record Advice(
        SignalRecommendation Recommendation,
        string Label,
        decimal UnrealizedPercent,
        string Summary);

    public static Advice Evaluate(
        IReadOnlyList<StockPrice> prices,
        decimal previousClose,
        decimal? sessionDayChangePercent)
    {
        if (prices.Count < 30 || previousClose <= 0)
        {
            return new Advice(SignalRecommendation.Hold, "Tut", 0, "Aynı gün tahmin için yetersiz veri.");
        }

        var latest = prices[^1];
        if (latest.Close <= 0)
        {
            return new Advice(SignalRecommendation.Hold, "Tut", 0, "Fiyat yok.");
        }

        var closes = prices.Select(x => x.Close).ToList();
        var pnl = sessionDayChangePercent ??
            Math.Round(((latest.Close - previousClose) / previousClose) * 100, 2);

        var rsi = RsiWilder(closes, 14);
        var ema10 = Ema(closes, 10);
        var ema20 = Ema(closes, 20);
        var ema50 = Ema(closes, 50);
        var (macd, macdSignal) = Macd(closes);
        var fiveDay = Performance(closes, 5);
        var volumeChange = VolumeChange(prices, 10);

        var range = latest.High - latest.Low;
        var closeInRange = range > 0
            ? (latest.Close - latest.Low) / range
            : 0.5m;
        var fadeFromHigh = latest.High > 0
            ? ((latest.High - latest.Close) / latest.High) * 100
            : 0m;

        var aboveEma20 = latest.Close > ema20;
        var shortUptrend = ema10 >= ema20 && ema20 >= ema50 * 0.995m;
        var macdOk = macd > macdSignal;
        var rsiBuyBand = rsi >= 40m && rsi <= 62m;
        var rsiOverbought = rsi > 70m;
        var bullishPressure = closeInRange >= 0.55m && fadeFromHigh <= 2.5m;
        var bearishPressure = closeInRange <= 0.35m || fadeFromHigh >= 3.5m;

        // --- Güçlü Sat / Sat: kalan seansta zayıflama / zarar kes ---
        if (pnl <= -3m || (pnl <= -1.5m && bearishPressure && !macdOk))
        {
            return Build(
                SignalRecommendation.StrongSell,
                pnl,
                $"Aynı gün tahmini: zayıf seans (%{pnl:N1}) → kapanışa Güçlü Sat.");
        }

        if (pnl <= -1m ||
            (bearishPressure && !aboveEma20 && !macdOk) ||
            (pnl >= 2m && fadeFromHigh >= 4m && closeInRange <= 0.30m) ||
            (rsiOverbought && bearishPressure && fiveDay > 4m))
        {
            return Build(
                SignalRecommendation.Sell,
                pnl,
                pnl <= -1m
                    ? $"Aynı gün tahmini: gün düşüşte (%{pnl:N1}) → Sat / zarar kes."
                    : $"Aynı gün tahmini: güç kaybı (zirve erimesi/zayıf kapanış) → Sat.");
        }

        // --- Al / Güçlü Al: kalan seansta yükseliş bekleniyor ---
        var sameDayBuy =
            aboveEma20 &&
            shortUptrend &&
            macdOk &&
            rsiBuyBand &&
            pnl >= -0.8m &&
            pnl <= 4.5m &&
            fiveDay > -2m &&
            volumeChange > -25m &&
            !bearishPressure;

        var strongBuyExtra =
            sameDayBuy &&
            bullishPressure &&
            pnl >= 0.2m &&
            volumeChange >= 0m &&
            rsi >= 45m && rsi <= 58m;

        if (strongBuyExtra)
        {
            return Build(
                SignalRecommendation.StrongBuy,
                pnl,
                $"Aynı gün tahmini: güçlü alım baskısı → gün içi Güçlü Al (kapanışa yükseliş adayı).");
        }

        if (sameDayBuy)
        {
            return Build(
                SignalRecommendation.Buy,
                pnl,
                $"Aynı gün tahmini: kısa trend + MACD/RSI uygun → gün içi Al (öğlene/kapanışa kâr hedefi).");
        }

        // Hafif eksi ama yapı bozulmamış → Tut (erken Sat yok)
        if (pnl > -1m && pnl < 0m && aboveEma20 && macdOk)
        {
            return Build(
                SignalRecommendation.Hold,
                pnl,
                $"Aynı gün tahmini: hafif eksi (%{pnl:N1}) ama yapı sağlam → Tut; netleşmesini bekle.");
        }

        return Build(
            SignalRecommendation.Hold,
            pnl,
            $"Aynı gün tahmini: net yön yok (%{pnl:N1}) → Tut.");
    }

    private static Advice Build(SignalRecommendation rec, decimal pnl, string summary)
    {
        var label = rec switch
        {
            SignalRecommendation.StrongBuy => "Güçlü Al",
            SignalRecommendation.Buy => "Al",
            SignalRecommendation.StrongSell => "Güçlü Sat",
            SignalRecommendation.Sell => "Sat",
            _ => "Tut"
        };
        return new Advice(rec, label, pnl, summary);
    }

    private static decimal Performance(IReadOnlyList<decimal> closes, int days)
    {
        if (closes.Count <= days) return 0;
        var start = closes[closes.Count - 1 - days];
        var end = closes[^1];
        return start == 0 ? 0 : ((end - start) / start) * 100;
    }

    private static decimal VolumeChange(IReadOnlyList<StockPrice> prices, int period)
    {
        if (prices.Count <= period) return 0;
        var latest = prices[^1].Volume;
        var avg = prices.Skip(prices.Count - period - 1).Take(period).Average(x => x.Volume);
        return avg == 0 ? 0 : ((latest - (decimal)avg) / (decimal)avg) * 100;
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
