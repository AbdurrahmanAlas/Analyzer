using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Teknik skorlama — orta vade (~10 islem gunu).
/// Mutlak kurallar:
/// 1) Al/Guclu Al sadece sikı kalite filtresinden gecenlere
/// 2) Gun kapanisi onceki kapanistan dusuk degilse Sat/Guclu Sat YASAK → Tut
/// 3) Sat sadece gun+hafta dusus ve bozulmus orta vadede
/// </summary>
public static class TechnicalScoreEngine
{
    public const int SignalHorizonTradingDays = 10;
    public const int BuyMinimumScore = 78;
    // Güçlü Al hâlâ seçicidir; 85 eşiği pratikte hiç sinyal üretmediği için
    // geçmiş doğrulama kapıları korunarak yalnız teknik eşik 83'e çekildi.
    public const int StrongBuyMinimumScore = 83;

    public sealed record ScoreResult(
        int Score,
        SignalRecommendation Recommendation,
        decimal Rsi,
        decimal Macd,
        decimal MacdSignal,
        decimal Ema20,
        decimal Ema50,
        decimal Ema200,
        decimal BollingerUpper,
        decimal BollingerMiddle,
        decimal BollingerLower,
        decimal MonthlyPerformancePercent,
        decimal VolumeChangePercent,
        IReadOnlyList<string> Reasons);

    public static ScoreResult Evaluate(
        IReadOnlyList<StockPrice> prices,
        decimal? sectorPerformancePercent = null)
    {
        if (prices.Count < 50)
        {
            return new ScoreResult(
                50,
                SignalRecommendation.Hold,
                50, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                ["Yeterli geçmiş veri yok."]);
        }

        var latest = prices[^1];
        var closes = prices.Select(x => x.Close).ToList();
        var reasons = new List<string>();

        var rsi = CalculateRsiWilder(closes, 14);
        var ema20 = CalculateLatestEma(closes, 20);
        var ema50 = CalculateLatestEma(closes, 50);
        var ema200 = CalculateLatestEma(closes, 200);
        var (macd, macdSignal) = CalculateMacd(closes);
        var (bollingerUpper, bollingerMiddle, bollingerLower) = CalculateBollingerBands(closes, 20);
        var monthlyPerformance = CalculatePerformance(closes, 22);
        var weeklyPerformance = CalculatePerformance(closes, 5);
        var dayPerformance = CalculatePerformance(closes, 1);
        var volumeChange = CalculateVolumeChange(prices, 20);
        var stochasticRsi = CalculateStochasticRsi(closes, 14, 3);
        var atrPercent = CalculateAtrPercent(prices, 14);
        var obvTrend = CalculateObvTrend(prices, 20);

        var aboveEma50 = latest.Close > ema50;
        var aboveEma200 = latest.Close > ema200;
        var goldenCross = ema50 > ema200;
        var macdBullish = macd > macdSignal && macd > 0;
        var shortTrendAligned = latest.Close > ema20 && ema20 >= ema50;
        var dayNotDown = dayPerformance >= 0m;
        var weekNotDown = weeklyPerformance >= 0m;
        var mediumTrendBroken = !aboveEma200 && monthlyPerformance < -8m;

        // Al filtresi — QUALITY_V49: dengeli
        var rsiOk = rsi >= 38m && rsi <= 70m;
        var notExtended = latest.Close <= bollingerUpper * 1.03m;
        var healthyWeekly = weeklyPerformance >= -3.0m && weeklyPerformance <= 12m;
        var healthyMonthly = monthlyPerformance >= -6m && monthlyPerformance <= 24m;
        var volumeOk = volumeChange >= -18m;
        var controlledDay = dayPerformance >= -1.5m && dayPerformance <= 3.8m;

        var qualityPass =
            (aboveEma50 || shortTrendAligned) &&
            (macdBullish || macd >= macdSignal) &&
            rsiOk &&
            notExtended &&
            healthyWeekly &&
            healthyMonthly &&
            volumeOk &&
            controlledDay &&
            dayPerformance < 3.8m;

        if (qualityPass)
        {
            var score = BuyMinimumScore;
            reasons.Add($"Kalite filtresi geçildi (hedef vade: {SignalHorizonTradingDays} işlem günü).");
            reasons.Add("QUALITY_V46 · sıkı Al.");

            if (rsi >= 48m && rsi <= 55m)
            {
                score += 3;
                reasons.Add("RSI ideal giriş bandında.");
            }

            if (volumeChange >= 15m)
            {
                score += 4;
                reasons.Add("Hacim güçlü.");
            }
            if (stochasticRsi >= 20m && stochasticRsi <= 80m) score += 2;
            if (obvTrend > 0) { score += 2; reasons.Add("OBV para girişi fiyatı destekliyor."); }
            if (atrPercent is > 0 and <= 8m) reasons.Add($"ATR oynaklığı kontrollü (%{atrPercent:N1}).");

            if (weeklyPerformance >= 0.5m && weeklyPerformance <= 4.0m)
            {
                score += 2;
            }

            if (sectorPerformancePercent is >= 1m)
            {
                score += 2;
            }

            if (shortTrendAligned && macdBullish && goldenCross)
            {
                score += 6;
            }

            score = Math.Clamp(score, BuyMinimumScore, 100);
            return BuildResult(
                score,
                rsi,
                macd,
                macdSignal,
                ema20,
                ema50,
                ema200,
                bollingerUpper,
                bollingerMiddle,
                bollingerLower,
                monthlyPerformance,
                volumeChange,
                reasons);
        }

        // Kalite yok → varsayılan Tut; Sat istisnai
        var scoreFallback = 52;
        reasons.Add("Sıkı alım filtresini geçmedi → Al yok (bu Sat demek değildir).");
        var bearishCount = 0;

        if (!aboveEma50) { scoreFallback -= 5; bearishCount++; reasons.Add("Fiyat EMA50 altında."); }
        else { scoreFallback += 2; }

        if (!aboveEma200) { scoreFallback -= 6; bearishCount++; reasons.Add("Fiyat EMA200 altında."); }
        else { scoreFallback += 2; }

        if (!goldenCross) { scoreFallback -= 3; bearishCount++; }

        if (!(macd > macdSignal))
        {
            scoreFallback -= 4;
            bearishCount++;
            reasons.Add("MACD zayıf.");
        }
        else
        {
            scoreFallback += 2;
        }

        if (rsi > 70m)
        {
            scoreFallback -= 3;
            reasons.Add("RSI yüksek (aşırı alım riski); yükselişte yine Sat değil.");
        }
        else if (rsi < 30m)
        {
            scoreFallback -= 2;
            bearishCount++;
        }

        if (weeklyPerformance < -3m)
        {
            scoreFallback -= 6;
            bearishCount++;
            reasons.Add("Son 5 gün zayıf.");
        }
        else if (weekNotDown)
        {
            scoreFallback += 3;
        }

        if (dayNotDown)
        {
            scoreFallback += 4;
            reasons.Add($"Gün düşüşte değil ({dayPerformance:N1}%): Sat yasak → Tut.");
        }
        else if (dayPerformance <= -2m)
        {
            scoreFallback -= 4;
            bearishCount++;
            reasons.Add("Gün içi düşüş.");
        }

        if (monthlyPerformance < -10m)
        {
            scoreFallback -= 5;
            bearishCount++;
        }

        if (volumeChange < -35m)
        {
            scoreFallback -= 2;
        }

        if (sectorPerformancePercent is < -4m)
        {
            scoreFallback -= 2;
        }

        // MUTLAK: gun veya hafta dusus degilse Sat yok
        if (dayNotDown || weekNotDown)
        {
            scoreFallback = Math.Max(scoreFallback, 45);
            reasons.Add("Kısa vade düşüşte değilken Sat/Güçlü Sat verilmez.");
        }

        var allowSell =
            !dayNotDown &&
            !weekNotDown &&
            dayPerformance < -0.5m &&
            weeklyPerformance < -1m &&
            bearishCount >= 4 &&
            mediumTrendBroken;

        if (allowSell)
        {
            scoreFallback = Math.Min(scoreFallback, 34);
            reasons.Add("Gün+hafta düşüş + bozulmuş trend: Sat.");
            if (bearishCount >= 5 && dayPerformance <= -2m && weeklyPerformance <= -4m)
            {
                scoreFallback = Math.Min(scoreFallback, 24);
                reasons.Add("Çoklu zayıf sinyal: Güçlü Sat.");
            }
        }
        else if (scoreFallback < 45)
        {
            scoreFallback = 45;
            reasons.Add("Sat teyidi yok → Tut.");
        }

        scoreFallback = Math.Clamp(scoreFallback, 0, 70);
        return BuildResult(
            scoreFallback,
            rsi,
            macd,
            macdSignal,
            ema20,
            ema50,
            ema200,
            bollingerUpper,
            bollingerMiddle,
            bollingerLower,
            monthlyPerformance,
            volumeChange,
            reasons);
    }

    private static ScoreResult BuildResult(
        int score,
        decimal rsi,
        decimal macd,
        decimal macdSignal,
        decimal ema20,
        decimal ema50,
        decimal ema200,
        decimal bollingerUpper,
        decimal bollingerMiddle,
        decimal bollingerLower,
        decimal monthlyPerformance,
        decimal volumeChange,
        List<string> reasons)
    {
        return new ScoreResult(
            score,
            GetRecommendation(score),
            Math.Round(rsi, 2),
            Math.Round(macd, 2),
            Math.Round(macdSignal, 2),
            Math.Round(ema20, 2),
            Math.Round(ema50, 2),
            Math.Round(ema200, 2),
            Math.Round(bollingerUpper, 2),
            Math.Round(bollingerMiddle, 2),
            Math.Round(bollingerLower, 2),
            Math.Round(monthlyPerformance, 2),
            Math.Round(volumeChange, 2),
            reasons.Take(6).ToList());
    }

    public static SignalRecommendation GetRecommendation(int score)
    {
        return score switch
        {
            >= StrongBuyMinimumScore => SignalRecommendation.StrongBuy,
            >= BuyMinimumScore => SignalRecommendation.Buy,
            >= 45 => SignalRecommendation.Hold,
            >= 28 => SignalRecommendation.Sell,
            _ => SignalRecommendation.StrongSell
        };
    }

    public static int GetRecommendationSortRank(SignalRecommendation recommendation)
    {
        // Güçlü Al → Al → Sat → Bekle → Güçlü Sat
        return recommendation switch
        {
            SignalRecommendation.StrongBuy => 0,
            SignalRecommendation.Buy => 1,
            SignalRecommendation.Sell => 2,
            SignalRecommendation.Hold => 3,
            SignalRecommendation.StrongSell => 4,
            _ => 3
        };
    }

    /// <summary>Wilder RSI — platformlarla daha uyumlu.</summary>
    private static decimal CalculateRsiWilder(IReadOnlyList<decimal> closes, int period)
    {
        if (closes.Count <= period)
        {
            return 50;
        }

        decimal avgGain = 0;
        decimal avgLoss = 0;

        for (var i = 1; i <= period; i++)
        {
            var change = closes[i] - closes[i - 1];
            if (change >= 0)
            {
                avgGain += change;
            }
            else
            {
                avgLoss += Math.Abs(change);
            }
        }

        avgGain /= period;
        avgLoss /= period;

        for (var i = period + 1; i < closes.Count; i++)
        {
            var change = closes[i] - closes[i - 1];
            var gain = change > 0 ? change : 0m;
            var loss = change < 0 ? Math.Abs(change) : 0m;
            avgGain = ((avgGain * (period - 1)) + gain) / period;
            avgLoss = ((avgLoss * (period - 1)) + loss) / period;
        }

        if (avgLoss == 0)
        {
            return 100;
        }

        if (avgGain == 0)
        {
            return 0;
        }

        var rs = avgGain / avgLoss;
        return 100 - (100 / (1 + rs));
    }

    private static decimal CalculateLatestEma(IReadOnlyList<decimal> values, int period)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var multiplier = 2m / (period + 1);
        var ema = values.Take(Math.Min(period, values.Count)).Average();

        for (var i = period; i < values.Count; i++)
        {
            ema = ((values[i] - ema) * multiplier) + ema;
        }

        return ema;
    }

    private static (decimal Macd, decimal Signal) CalculateMacd(IReadOnlyList<decimal> closes)
    {
        var ema12 = CalculateEmaSeries(closes, 12);
        var ema26 = CalculateEmaSeries(closes, 26);
        var macdSeries = ema12.Zip(ema26, (fast, slow) => fast - slow).ToList();
        var signal = CalculateLatestEma(macdSeries, 9);
        return (macdSeries[^1], signal);
    }

    private static IReadOnlyList<decimal> CalculateEmaSeries(IReadOnlyList<decimal> values, int period)
    {
        if (values.Count == 0)
        {
            return Array.Empty<decimal>();
        }

        var multiplier = 2m / (period + 1);
        var ema = values[0];
        var series = new List<decimal>(values.Count);

        foreach (var value in values)
        {
            ema = ((value - ema) * multiplier) + ema;
            series.Add(ema);
        }

        return series;
    }

    private static (decimal Upper, decimal Middle, decimal Lower) CalculateBollingerBands(
        IReadOnlyList<decimal> closes,
        int period)
    {
        var window = closes.TakeLast(Math.Min(period, closes.Count)).ToList();
        var middle = window.Average();
        var variance = window.Average(x => Math.Pow((double)(x - middle), 2));
        var standardDeviation = (decimal)Math.Sqrt(variance);
        return (middle + (2 * standardDeviation), middle, middle - (2 * standardDeviation));
    }

    private static decimal CalculatePerformance(IReadOnlyList<decimal> closes, int tradingDays)
    {
        // tradingDays=1 → onceki kapanistan bugune; 22 → ~1 ay
        if (closes.Count <= tradingDays)
        {
            return 0;
        }

        var start = closes[closes.Count - 1 - tradingDays];
        var end = closes[^1];

        if (start == 0)
        {
            return 0;
        }

        return ((end - start) / start) * 100;
    }

    private static decimal CalculateVolumeChange(IReadOnlyList<StockPrice> prices, int period)
    {
        if (prices.Count <= period)
        {
            return 0;
        }

        var latestVolume = prices[^1].Volume;
        var averageVolume = prices
            .Skip(prices.Count - period - 1)
            .Take(period)
            .Average(x => x.Volume);

        if (averageVolume == 0)
        {
            return 0;
        }

        return ((latestVolume - (decimal)averageVolume) / (decimal)averageVolume) * 100;
    }

    private static decimal CalculateStochasticRsi(IReadOnlyList<decimal> closes, int period, int smooth)
    {
        if (closes.Count < period + 2) return 50m;
        var rsiValues = new List<decimal>();
        for (var i = period; i < closes.Count; i++) rsiValues.Add(CalculateRsiWilder(closes.Take(i + 1).ToList(), period));
        var window = rsiValues.TakeLast(Math.Min(period, rsiValues.Count)).ToList();
        var min = window.Min(); var max = window.Max();
        if (max == min) return 50m;
        return ((rsiValues[^1] - min) / (max - min)) * 100m;
    }

    private static decimal CalculateAtrPercent(IReadOnlyList<StockPrice> prices, int period)
    {
        if (prices.Count < 2) return 0m;
        var start = Math.Max(1, prices.Count - period);
        var ranges = new List<decimal>();
        for (var i = start; i < prices.Count; i++)
        {
            var p = prices[i]; var prev = prices[i - 1].Close;
            ranges.Add(Math.Max(p.High - p.Low, Math.Max(Math.Abs(p.High - prev), Math.Abs(p.Low - prev))));
        }
        var close = prices[^1].Close;
        return close == 0 ? 0 : ranges.Average() / close * 100m;
    }

    private static decimal CalculateObvTrend(IReadOnlyList<StockPrice> prices, int period)
    {
        if (prices.Count < period + 1) return 0m;
        decimal obv = 0; var values = new List<decimal>();
        for (var i = 1; i < prices.Count; i++) { obv += prices[i].Close > prices[i - 1].Close ? prices[i].Volume : prices[i].Close < prices[i - 1].Close ? -prices[i].Volume : 0; values.Add(obv); }
        var recent = values.TakeLast(period).ToList();
        return recent.Count < 2 ? 0 : recent[^1] - recent[0];
    }
}
