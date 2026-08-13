using Analyzer.Application.Models;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Makro haber bias’ını hisse skor / isabet / Al eşiğine uygular.
/// </summary>
public static class MacroNewsImpactApplier
{
    public static void Apply(IList<StockAnalysisResult> results, MacroNewsImpact impact)
    {
        if (results.Count == 0 || impact is null)
        {
            return;
        }

        var scoreBias = Math.Clamp(impact.ScoreBias, -10m, 10m);
        var hitBias = Math.Clamp(impact.HitRateBias, -8m, 8m);
        var caution = impact.HasUpcomingEvent || impact.Stance is "Caution" or "RiskOff";

        foreach (var r in results)
        {
            if (!r.ParticipationCompliance.IsCompliant)
            {
                // Sadece katılım planını hedefle; genel skora hafif yansıt
                if (scoreBias != 0)
                {
                    r.Score = Math.Clamp(r.Score + (int)Math.Round(scoreBias * 0.5m), 0, 100);
                }

                continue;
            }

            r.Score = Math.Clamp(r.Score + (int)Math.Round(scoreBias), 0, 100);

            if (r.SameDayHitRatePercent > 0)
            {
                r.SameDayHitRatePercent = Math.Clamp(
                    Math.Round(r.SameDayHitRatePercent + hitBias, 1), 0, 99);
            }

            if (r.OpportunityHitRatePercent > 0)
            {
                r.OpportunityHitRatePercent = Math.Clamp(
                    Math.Round(r.OpportunityHitRatePercent + hitBias, 1), 0, 99);
            }

            if (r.NextDayPlus2HitRatePercent > 0)
            {
                r.NextDayPlus2HitRatePercent = Math.Clamp(
                    Math.Round(r.NextDayPlus2HitRatePercent + hitBias, 1), 0, 99);
            }

            if (r.NextDaySurgeHitRatePercent > 0)
            {
                r.NextDaySurgeHitRatePercent = Math.Clamp(
                    Math.Round(r.NextDaySurgeHitRatePercent + hitBias, 1), 0, 99);
            }

            if (r.OpportunityConfidence > 0)
            {
                r.OpportunityConfidence = Math.Clamp(
                    r.OpportunityConfidence + (int)Math.Round(hitBias), 40, 95);
            }

            // Risk-off / olay öncesi: zayıf Al → Bekle (Güçlü Al korunur)
            if (caution
                && scoreBias <= -3m
                && r.SameDayRecommendation == SignalRecommendation.Buy
                && r.Score < 82)
            {
                r.SameDayRecommendation = SignalRecommendation.Hold;
                r.SameDayLabel = "Bekle";
                r.SameDaySummary = "Makro haber riski · Al → Bekle. " + impact.Summary;
            }

            // Risk-on: yüksek skorlu Bekle → Al (sınırlı)
            if (impact.Stance == "RiskOn"
                && scoreBias >= 4m
                && r.SameDayRecommendation == SignalRecommendation.Hold
                && r.Score >= 78
                && (r.SessionDayChangePercent ?? 0m) is > -1.5m and < 3.5m)
            {
                r.SameDayRecommendation = SignalRecommendation.Buy;
                r.SameDayLabel = "Al";
                r.SameDaySummary = "Makro haber desteği · Bekle → Al. " + impact.Summary;
                if (r.SameDayHitRatePercent <= 0)
                {
                    r.SameDayHitRatePercent = Math.Clamp(60m + hitBias, 50, 75);
                }
            }

            // 10g öneriyi skora göre hizala
            if (r.Score >= TechnicalScoreEngine.StrongBuyMinimumScore
                && r.Recommendation is SignalRecommendation.Hold or SignalRecommendation.Buy)
            {
                r.Recommendation = SignalRecommendation.StrongBuy;
            }
            else if (r.Score >= TechnicalScoreEngine.BuyMinimumScore
                     && r.Recommendation == SignalRecommendation.Hold)
            {
                r.Recommendation = SignalRecommendation.Buy;
            }
            else if (r.Score < 45
                     && r.Recommendation is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
            {
                r.Recommendation = SignalRecommendation.Hold;
            }
        }
    }

    /// <summary>Plan tahmini getirisine makro bias ekle.</summary>
    public static void ApplyToPlan(DailyTradePlan plan, MacroNewsImpact impact)
    {
        if (plan is null || impact is null || impact.ExpectedGainBiasPercent == 0)
        {
            return;
        }

        var bias = Math.Clamp(impact.ExpectedGainBiasPercent, -0.5m, 0.5m);
        AdjustItems(plan.Buys, bias);
        AdjustItems(plan.OpportunityBuys, bias);
    }

    private static void AdjustItems(IReadOnlyList<DailyTradePlanItem> items, decimal bias)
    {
        foreach (var item in items)
        {
            item.ExpectedGainPercent = Math.Round(item.ExpectedGainPercent + bias, 2);
            item.ExpectedGainText = $"≈ +%{Math.Max(0.1m, item.ExpectedGainPercent):N1}";
            if (!string.IsNullOrEmpty(item.Summary) && !item.Summary.Contains("Makro", StringComparison.Ordinal))
            {
                item.Summary += bias >= 0
                    ? $" · makro +%{bias:N1}"
                    : $" · makro %{bias:N1}";
            }
        }
    }
}
