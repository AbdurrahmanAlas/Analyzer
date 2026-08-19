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

            if (r.OpportunityConfidence > 0)
            {
                r.OpportunityConfidence = Math.Clamp(
                    r.OpportunityConfidence + (int)Math.Round(scoreBias * 0.5m), 40, 95);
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

            // Haber tek başına ölçülmemiş isabet veya yeni Al sinyali üretmez;
            // yalnızca mevcut teknik sinyali risk yükseldiğinde aşağı çekebilir.
            if (r.Score < 45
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
            item.ExpectedGainPercent = Math.Max(0.1m, Math.Round(item.ExpectedGainPercent + bias, 2));
            item.ExpectedGainText = $"≈ +%{item.ExpectedGainPercent:N1}";
            if (!string.IsNullOrEmpty(item.Summary) && !item.Summary.Contains("Makro", StringComparison.Ordinal))
            {
                item.Summary += bias >= 0
                    ? $" · makro +%{bias:N1}"
                    : $" · makro %{bias:N1}";
            }
        }
    }
}
