using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Kısa vade (2 işlem günü): yükselen trendde kontrollü geri çekilme / toparlanma Al’ı.
/// </summary>
public static class ShortHorizonScoreEngine
{
    public const int HorizonTradingDays = 2;
    public const int BuyMinimumScore = TechnicalScoreEngine.BuyMinimumScore;
    public const int StrongBuyMinimumScore = TechnicalScoreEngine.StrongBuyMinimumScore;

    public sealed record ShortHorizonResult(
        int Score,
        SignalRecommendation Recommendation,
        IReadOnlyList<string> Reasons);

    public static ShortHorizonResult Evaluate(IReadOnlyList<StockPrice> prices)
    {
        if (prices.Count < 50)
        {
            return new ShortHorizonResult(50, SignalRecommendation.Hold, ["2 gün analiz için yetersiz veri."]);
        }

        var closes = prices.Select(x => x.Close).ToList();
        var latest = prices[^1];
        var reasons = new List<string>();

        var rsi = CalculateRsiWilder(closes, 14);
        var ema10 = CalculateLatestEma(closes, 10);
        var ema20 = CalculateLatestEma(closes, 20);
        var ema50 = CalculateLatestEma(closes, 50);
        var (macd, macdSignal) = CalculateMacd(closes);
        var (bbUpper, bbMid, _) = Bollinger(closes, 20);
        var day = Performance(closes, 1);
        var twoDay = Performance(closes, 2);
        var fiveDay = Performance(closes, 5);
        var tenDay = Performance(closes, 10);
        var volumeChange = VolumeChange(prices, 10);

        var aboveEma50 = latest.Close > ema50;
        var uptrend = ema20 > ema50 && tenDay > 0;
        var macdOk = macd > macdSignal;
        var dayNotDown = day >= 0m;

        // Kurulum A: trend içi geri çekilme (sıkı)
        var pullbackBuy =
            aboveEma50 &&
            uptrend &&
            latest.Close >= ema20 * 0.99m &&
            latest.Close <= bbMid * 1.01m &&
            rsi >= 42m && rsi <= 50m &&
            day >= -1.2m && day <= 0.5m &&
            twoDay >= -2.5m && twoDay <= 0.8m &&
            fiveDay > 0.5m &&
            macdOk &&
            macd > 0m &&
            volumeChange >= 5m &&
            latest.Close < bbUpper;

        // Kurulum B: kontrollü toparlanma (daha sıkı hacim)
        var bounceBuy =
            aboveEma50 &&
            uptrend &&
            rsi >= 42m && rsi <= 48m &&
            day >= 0.5m && day <= 2.0m &&
            twoDay >= -2.5m && twoDay <= 0.5m &&
            macdOk &&
            macd > 0m &&
            volumeChange >= 15m &&
            latest.Close > ema10;

        if (pullbackBuy || bounceBuy)
        {
            var score = BuyMinimumScore;
            reasons.Add(pullbackBuy
                ? $"Trend içi geri çekilme Al (~{HorizonTradingDays} gün)."
                : $"Kontrollü toparlanma Al (~{HorizonTradingDays} gün).");
            reasons.Add("EMA50 üstü + RSI 42–50 + MACD>0 + hacim teyidi.");

            if (rsi >= 44m && rsi <= 48m) score += 3;
            if (volumeChange >= 15m) score += 3;
            if (fiveDay >= 1m && fiveDay <= 6m) score += 2;

            score = Math.Clamp(score, BuyMinimumScore, 100);
            return new ShortHorizonResult(score, Map(score), reasons);
        }

        var scoreFallback = 52;
        var bearish = 0;
        reasons.Add("Sıkı 2g Al kurulumu yok → Tut.");

        if (!aboveEma50) { scoreFallback -= 8; bearish++; }
        else scoreFallback += 2;
        if (!macdOk) { scoreFallback -= 5; bearish++; }
        else scoreFallback += 2;
        if (rsi > 70m) scoreFallback -= 5;
        if (rsi < 30m) { scoreFallback -= 2; bearish++; }
        if (twoDay < -2.5m) { scoreFallback -= 8; bearish++; }
        else if (twoDay > 0) scoreFallback += 2;

        if (dayNotDown) scoreFallback = Math.Max(scoreFallback, 45);
        else if (day <= -2.5m) { scoreFallback -= 6; bearish++; }

        var allowSell = !dayNotDown && twoDay < -2.5m && !aboveEma50 && bearish >= 4;
        if (allowSell)
        {
            scoreFallback = Math.Min(scoreFallback, 32);
            if (day <= -3.5m) scoreFallback = Math.Min(scoreFallback, 24);
        }
        else if (scoreFallback < 45) scoreFallback = 45;

        scoreFallback = Math.Clamp(scoreFallback, 0, 70);
        return new ShortHorizonResult(scoreFallback, Map(scoreFallback), reasons.Take(5).ToList());
    }

    private static SignalRecommendation Map(int score) => score switch
    {
        >= StrongBuyMinimumScore => SignalRecommendation.StrongBuy,
        >= BuyMinimumScore => SignalRecommendation.Buy,
        >= 45 => SignalRecommendation.Hold,
        >= 28 => SignalRecommendation.Sell,
        _ => SignalRecommendation.StrongSell
    };

    private static (decimal Upper, decimal Middle, decimal Lower) Bollinger(IReadOnlyList<decimal> closes, int period)
    {
        var window = closes.TakeLast(Math.Min(period, closes.Count)).ToList();
        var mid = window.Average();
        var variance = window.Average(x => Math.Pow((double)(x - mid), 2));
        var sd = (decimal)Math.Sqrt(variance);
        return (mid + 2 * sd, mid, mid - 2 * sd);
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

    private static decimal CalculateRsiWilder(IReadOnlyList<decimal> closes, int period)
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

    private static decimal CalculateLatestEma(IReadOnlyList<decimal> values, int period)
    {
        if (values.Count == 0) return 0;
        var m = 2m / (period + 1);
        var ema = values.Take(Math.Min(period, values.Count)).Average();
        for (var i = period; i < values.Count; i++)
            ema = ((values[i] - ema) * m) + ema;
        return ema;
    }

    private static (decimal Macd, decimal Signal) CalculateMacd(IReadOnlyList<decimal> closes)
    {
        var e12 = EmaSeries(closes, 12);
        var e26 = EmaSeries(closes, 26);
        var macd = e12.Zip(e26, (a, b) => a - b).ToList();
        return (macd[^1], CalculateLatestEma(macd, 9));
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
