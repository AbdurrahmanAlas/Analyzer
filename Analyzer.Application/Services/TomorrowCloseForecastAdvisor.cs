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
        var day = stock.SessionDayChangePercent ?? 0m;
        if (day is >= 0m and <= 3.5m) score += 2m;
        else if (day > 5m) score -= 6m; // gün sonu peşinden koşma filtresi
        else if (day < -3.5m) score -= 4m;

        var historicalHit = ResolveHistoricalHit(stock);
        if (historicalHit > 0)
        {
            score += Math.Clamp((historicalHit - 50m) * 0.20m, -4m, 7m);
        }

        if (stock.NextDaySurgeCandidate) score += 10m;
        else if (stock.NextDayPlus2Candidate) score += 6m;
        else if (stock.OpportunityCandidate) score += stock.OpportunityStrong ? 5m : 2m;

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
        var recommendation = Map(score, historicalHit, stock);

        var rangeBoost = Math.Clamp((confidence - 60m) / 50m, 0m, 0.45m);
        var (low, high, note) = recommendation switch
        {
            SignalRecommendation.StrongBuy => (0.9m + rangeBoost, 2.2m + rangeBoost, "Trend + momentum + geçmiş kurulum birlikte olumlu."),
            SignalRecommendation.Buy => (0.3m + rangeBoost, 1.1m + rangeBoost, "Pozitif kurulum var; açılıştan sonra yeniden teyit gerekir."),
            SignalRecommendation.StrongSell => (-3.0m, -1.1m, "Negatif trend ve momentum baskın; yeni alım planlanmaz."),
            SignalRecommendation.Sell => (-1.7m, -0.4m, "Zayıflık riski baskın; pozisyon korunmalı."),
            _ => (0m, 0m, "Yön teyidi yeterli değil; işlem açmak yerine izle.")
        };
        if (macroNews is not null && macroNews.ScoreBias != 0)
        {
            note += $" Makro haber etkisi: {macroNews.StanceLabel} ({macroNews.ScoreBias:+0.0;-0.0;0} puan).";
        }

        if (recommendation == SignalRecommendation.Hold)
        {
            return new Forecast(recommendation, confidence, "—", "Belirsiz", note, "—", "—");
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

    private static SignalRecommendation Map(decimal score, decimal hit, StockAnalysisResult stock)
    {
        var samples = Math.Max(stock.NextDaySurgeSampleCount, stock.NextDayPlus2SampleCount);
        var enoughEvidence = stock.NextDaySurgeCandidate || (hit >= 60m && samples >= 5);
        var strongEvidence = stock.NextDaySurgeCandidate || (hit >= 65m && samples >= 8);
        var technicalBuy = stock.Score >= 60 && stock.ShortHorizonScore >= 55 &&
            stock.Close > stock.Ema50 && stock.Macd >= stock.MacdSignal;
        var strongBlocked = stock.SameDayRecommendation == SignalRecommendation.StrongSell;
        if (score >= 82m && strongEvidence && !strongBlocked) return SignalRecommendation.StrongBuy;
        if (score >= 61m && (enoughEvidence || technicalBuy) && !strongBlocked) return SignalRecommendation.Buy;
        if (score <= 20m) return SignalRecommendation.StrongSell;
        if (score <= 31m) return SignalRecommendation.Sell;
        return SignalRecommendation.Hold;
    }

    private static decimal ResolveHistoricalHit(StockAnalysisResult stock)
    {
        if (stock.NextDaySurgeHitRatePercent > 0) return stock.NextDaySurgeHitRatePercent;
        if (stock.NextDayPlus2HitRatePercent > 0) return stock.NextDayPlus2HitRatePercent;
        if (stock.OpportunityHitRatePercent > 0) return stock.OpportunityHitRatePercent;
        return 0m;
    }
}
