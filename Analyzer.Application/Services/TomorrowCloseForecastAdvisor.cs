using Analyzer.Application.Models;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Gün sonu verisinden sonraki işlem gününün kapanış yönünü tahmin eder.
/// Bu model güven puanı üretir; fiyat ve getiri garantisi vermez.
/// </summary>
public static class TomorrowCloseForecastAdvisor
{
    public sealed record Forecast(
        SignalRecommendation Recommendation,
        int Confidence,
        string CloseEstimateText,
        string MoveText,
        string Note,
        string BuyAt,
        string SellAt);

    public static Forecast Evaluate(StockAnalysisResult stock, MacroNewsImpact? macroNews = null)
    {
        var score = 50m;
        score += (stock.Score - 50m) * 0.45m;
        score += (stock.ShortHorizonScore - 50m) * 0.25m;

        if (stock.Close > stock.Ema50) score += 6m; else score -= 7m;
        if (stock.Ema20 > stock.Ema50) score += 4m; else score -= 4m;
        if (stock.Macd >= stock.MacdSignal) score += 5m; else score -= 5m;
        if (stock.Rsi is >= 42m and <= 65m) score += 3m;
        else if (stock.Rsi > 75m) score -= 5m;
        else if (stock.Rsi < 30m) score -= 4m;

        score += Math.Clamp(stock.VolumeChangePercent / 12m, -5m, 5m);
        score += Math.Clamp(stock.SectorPerformancePercent / 2m, -4m, 4m);
        score += Math.Clamp(stock.MonthlyPerformancePercent / 8m, -4m, 4m);

        var relativeVolume = stock.AverageVolume20 > 0
            ? (decimal)stock.Volume / stock.AverageVolume20
            : 1m;
        if (relativeVolume >= 1.35m) score += 3m;
        else if (relativeVolume < 0.65m) score -= 3m;

        var intradayRangePercent = stock.Close > 0
            ? (stock.High - stock.Low) / stock.Close * 100m
            : 0m;
        if (intradayRangePercent > 6m) score -= 4m;
        else if (intradayRangePercent is > 0m and <= 3m) score += 1m;
        if (stock.BollingerUpper > 0 && stock.Close >= stock.BollingerUpper * 0.99m) score -= 3m;
        var day = stock.SessionDayChangePercent ?? 0m;
        if (day is >= 0m and <= 3.5m) score += 2m;
        else if (day > 5m) score -= 6m; // gün sonu peşinden koşma filtresi
        else if (day < -3.5m) score -= 4m;

        var evidence = ResolveEvidence(stock);
        var historicalHit = evidence.HitRatePercent;
        if (historicalHit > 0)
        {
            score += Math.Clamp((historicalHit - 50m) * 0.20m, -4m, 7m);
        }

        if (stock.NextDaySurgeCandidate) score += 6m;
        else if (stock.NextDayPlus2Candidate) score += 3m;

        // Aynı gün sinyali, yarın modelinde tek başına veto değildir: gün içi
        // kâr satışı ertesi gün toparlanmaya dönüşebilir. Sadece yumuşak ağırlık.
        if (stock.SameDayRecommendation == SignalRecommendation.StrongSell) score -= 10m;
        else if (stock.SameDayRecommendation == SignalRecommendation.Sell) score -= 4m;
        if (stock.ProfitChainSuggestSell) score -= 3m;

        // Haber/makro etkisi teknik kararı tek başına tersine çeviremez;
        // yalnızca güveni yumuşak biçimde ayarlar.
        if (macroNews is not null)
        {
            score += Math.Clamp(macroNews.ScoreBias, -8m, 8m);
        }

        score = Math.Clamp(score, 0m, 100m);
        var confidence = Math.Clamp((int)Math.Round(50m + (score - 50m) * 0.72m), 25, 88);
        var recommendation = Map(score, evidence, stock);

        var rangeBoost = Math.Clamp((confidence - 60m) / 50m, 0m, 0.45m);
        var (low, high, note) = recommendation switch
        {
            SignalRecommendation.StrongBuy => (0.9m + rangeBoost, 2.2m + rangeBoost, "Teknik kurulum ve geçmiş doğrulama birlikte geçti."),
            SignalRecommendation.Buy => (0.3m + rangeBoost, 1.1m + rangeBoost, "Pozitif kurulum geçmiş kanıt eşiğini geçti; açılışta yeniden teyit gerekir."),
            _ => (0m, 0m, $"Yarın için Al kanıtı yok. {evidence.Summary} İşlem açmak yerine izle.")
        };
        if (macroNews is not null && macroNews.ScoreBias != 0)
        {
            note += $" Makro haber etkisi: {macroNews.StanceLabel} ({macroNews.ScoreBias:+0.0;-0.0;0} puan).";
        }
        note += $" Kontrol: teknik trend, RSI/MACD, hacim {relativeVolume:N1}x, sektör {stock.SectorPerformancePercent:+0.0;-0.0;0}%, aylık trend {stock.MonthlyPerformancePercent:+0.0;-0.0;0}% ve oynaklık {intradayRangePercent:N1}%.";
        note += " F/K, PD/DD, ROE, borç ve bilanço verisi bu veri kaynağında yoksa puana eklenmez; değer uydurulmaz.";

        if (recommendation == SignalRecommendation.Hold)
        {
            // Kanıt kapısını geçmemek "hiç yön hesaplanamadı" demek değildir.
            // İşlem sinyali üretmeden düşük güvenli kapanış senaryosunu göster.
            var rawMid = Math.Clamp((score - 50m) / 22m, -1.2m, 1.2m);
            var spread = Math.Clamp(0.28m + intradayRangePercent / 20m, 0.30m, 0.65m);
            var watchLow = Math.Round(rawMid - spread, 1);
            var watchHigh = Math.Round(rawMid + spread, 1);
            var direction = watchLow > 0m
                ? "Yukarı eğilim"
                : watchHigh < 0m
                    ? "Aşağı risk"
                    : "Yatay bant";
            var watchMid = (watchLow + watchHigh) / 2m;
            var watchClose = Math.Round(stock.Close * (1m + watchMid / 100m), 2);
            var watchMove = $"{direction} · {(watchLow >= 0 ? "+" : "-")}%{Math.Abs(watchLow):N1} – {(watchHigh >= 0 ? "+" : "-")}%{Math.Abs(watchHigh):N1}";
            return new Forecast(
                recommendation,
                confidence,
                $"₺{watchClose:N2}",
                watchMove,
                note + " Bu düşük güvenli yön senaryosudur; Al sinyali değildir.",
                "—",
                "—");
        }

        var mid = (low + high) / 2m;
        var estimatedClose = Math.Round(stock.Close * (1m + mid / 100m), 2);
        var move = mid >= 0
            ? $"↑ +%{low:N1} – +%{high:N1}"
            : $"↓ -%{Math.Abs(low):N1} – -%{Math.Abs(high):N1}";
        var (buyAt, sellAt) = recommendation switch
        {
            SignalRecommendation.StrongBuy => ("10:10 teyit", "17:40 sat"),
            SignalRecommendation.Buy => ("10:20 teyit", "17:15 sat"),
            SignalRecommendation.Sell or SignalRecommendation.StrongSell => ("Alma", "—"),
            _ => ("—", "—")
        };
        return new Forecast(recommendation, confidence, $"₺{estimatedClose:N2}", move, note, buyAt, sellAt);
    }

    private static SignalRecommendation Map(decimal score, ValidatedSignalGate.Verdict evidence, StockAnalysisResult stock)
    {
        if (!evidence.IsVerified) return SignalRecommendation.Hold;
        if (score >= 80m && evidence.IsStrong) return SignalRecommendation.StrongBuy;
        if (score >= 65m) return SignalRecommendation.Buy;
        return SignalRecommendation.Hold;
    }

    private static ValidatedSignalGate.Verdict ResolveEvidence(StockAnalysisResult stock)
    {
        return new[]
            {
                ValidatedSignalGate.Evaluate(stock.NextDaySurgeHitRatePercent, stock.NextDaySurgeSampleCount),
                ValidatedSignalGate.Evaluate(stock.NextDayPlus2HitRatePercent, stock.NextDayPlus2SampleCount)
            }
            .OrderByDescending(x => x.IsVerified)
            .ThenByDescending(x => x.IsStrong)
            .ThenByDescending(x => x.WilsonLowerBoundPercent)
            .ThenByDescending(x => x.SampleCount)
            .First();
    }
}
