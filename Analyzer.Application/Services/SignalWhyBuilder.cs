using System.Globalization;
using Analyzer.Application.Models;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Hisse satırındaki “göz” popup: neden Al / Güçlü Al / Sat.
/// </summary>
public static class SignalWhyBuilder
{
    public static IReadOnlyList<string> Build(
        StockAnalysisResult stock,
        DailyTradePlanItem? tomorrowPlan,
        MacroNewsImpact? macroNews)
    {
        var lines = new List<string>();
        var tr = CultureInfo.GetCultureInfo("tr-TR");

        lines.Add($"{stock.Symbol} · skor {stock.Score}");

        if (stock.ParticipationCompliance.IsCompliant)
        {
            lines.Add("Katılım uygun (XKTUM)");
        }
        else
        {
            lines.Add($"Katılım: {stock.ParticipationCompliance.Status}");
        }

        // Bugün — ne diyor + neden
        lines.Add(
            $"Bugün sinyal: {stock.SameDayLabel}"
            + (stock.SameDayHitRatePercent > 0
                ? $" · geçmiş isabet %{stock.SameDayHitRatePercent.ToString("N0", tr)}"
                  + (stock.SameDayHitSampleCount > 0 ? $" ({stock.SameDayHitSampleCount} örnek)" : "")
                : ""));
        if (!string.IsNullOrWhiteSpace(stock.SameDaySummary))
        {
            lines.Add("Neden: " + Trim(stock.SameDaySummary, 140));
        }
        else
        {
            lines.Add(ExplainSameDayLabel(stock.SameDayLabel));
        }

        // Yarın
        if (tomorrowPlan is not null)
        {
            lines.Add(
                $"Yarın: {tomorrowPlan.SignalText}"
                + (tomorrowPlan.HitRatePercent is > 0
                    ? $" · isabet {tomorrowPlan.HitRateText}"
                    : "")
                + (!string.IsNullOrEmpty(tomorrowPlan.ExpectedGainText)
                    ? $" · {tomorrowPlan.ExpectedGainText}"
                    : ""));
            if (!string.IsNullOrWhiteSpace(tomorrowPlan.Summary))
            {
                lines.Add("• " + Trim(tomorrowPlan.Summary, 120));
            }

            if (!string.IsNullOrEmpty(tomorrowPlan.Source))
            {
                lines.Add($"Kaynak: {tomorrowPlan.Source}");
            }
        }
        else if (stock.NextDaySurgeCandidate)
        {
            lines.Add(
                $"Yarın: Güçlü Al (≥+%5) · isabet %{stock.NextDaySurgeHitRatePercent.ToString("N0", tr)} · güven ~%{stock.NextDaySurgeConfidence}");
            AddReasons(lines, stock.NextDaySurgeReasons);
        }
        else if (stock.NextDayPlus2Candidate)
        {
            lines.Add(
                $"Yarın: Al (≥+%1) · isabet %{stock.NextDayPlus2HitRatePercent.ToString("N0", tr)}");
            AddReasons(lines, stock.NextDayPlus2Reasons);
        }
        else if (stock.OpportunityCandidate)
        {
            lines.Add(
                $"Yarın/fırsat: {(stock.OpportunityStrong ? "Güçlü Al" : "Al")}"
                + (stock.OpportunityHitRatePercent > 0
                    ? $" · isabet %{stock.OpportunityHitRatePercent.ToString("N0", tr)}"
                    : ""));
            AddReasons(lines, stock.OpportunityReasons);
        }
        else
        {
            lines.Add("Yarın: Bekle (plan adayı değil)");
        }

        // Teknik
        lines.Add(
            $"Teknik: RSI {stock.Rsi.ToString("N0", tr)} · MACD {(stock.Macd >= stock.MacdSignal ? "olumlu" : "zayıf")}"
            + $" · hacim %{stock.VolumeChangePercent.ToString("N0", tr)}");
        AddReasons(lines, stock.Reasons);
        AddReasons(lines, stock.ShortHorizonReasons);

        // Makro haber
        if (macroNews is not null
            && (macroNews.ScoreBias != 0 || macroNews.HitRateBias != 0 || macroNews.HasUpcomingEvent))
        {
            lines.Add(
                $"Haber etkisi: {macroNews.StanceLabel}"
                + $" · skor {FormatBias(macroNews.ScoreBias)}"
                + $" · isabet {FormatBias(macroNews.HitRateBias)} puan");
            if (macroNews.HasUpcomingEvent && !string.IsNullOrWhiteSpace(macroNews.UpcomingEventNote))
            {
                lines.Add("• " + Trim(macroNews.UpcomingEventNote, 110));
            }
            else if (!string.IsNullOrWhiteSpace(macroNews.Summary))
            {
                lines.Add("• " + Trim(macroNews.Summary, 110));
            }
        }

        if (stock.SessionDayChangePercent is decimal day)
        {
            lines.Add($"Gün %: {(day >= 0 ? "+" : "")}{day.ToString("N2", tr)}");
        }

        if (!string.IsNullOrWhiteSpace(stock.ProfitChainLabel))
        {
            lines.Add("Kâr zinciri: " + stock.ProfitChainLabel);
            if (!string.IsNullOrWhiteSpace(stock.ProfitChainSummary))
            {
                lines.Add("• " + Trim(stock.ProfitChainSummary, 140));
            }
        }

        lines.Add("⚠ Garanti yok · yanlış olabilir · zararı göze almadan alma.");

        return lines.Take(18).ToList();
    }

    private static string ExplainSameDayLabel(string label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return "Neden: net kurulum yok → Bekle.";
        }

        if (label.Contains("Güçlü Al", StringComparison.OrdinalIgnoreCase))
        {
            return "Neden: sıkı kurulum + yüksek geçmiş isabet (yine de garanti değil).";
        }

        if (label.Contains("Al", StringComparison.OrdinalIgnoreCase)
            && !label.Contains("değil", StringComparison.OrdinalIgnoreCase))
        {
            return "Neden: Al kurulumu + yeterli isabet · Güçlü Al kadar sıkı değil.";
        }

        if (label.Contains("Güçlü Sat", StringComparison.OrdinalIgnoreCase))
        {
            return "Neden: gün içi zarar / zayıflama → çıkış ağırlıklı.";
        }

        if (label.Contains("Sat", StringComparison.OrdinalIgnoreCase))
        {
            return "Neden: eksi gün veya tepeyi bırakma → kâr/zarar koru.";
        }

        return "Neden: kurulum veya isabet yetmedi → Bekle (alma).";
    }

    public static (string Text, string Badge, string Rec, string Summary, decimal Hit) ResolveTomorrow(
        StockAnalysisResult stock,
        DailyTradePlanItem? planItem)
    {
        if (planItem is not null)
        {
            var rec = planItem.SignalText.Contains("Güçlü", StringComparison.OrdinalIgnoreCase)
                ? "StrongBuy"
                : planItem.SignalText.Contains("Al", StringComparison.OrdinalIgnoreCase)
                    ? "Buy"
                    : "Hold";
            return (
                planItem.SignalText,
                planItem.SignalBadge,
                rec,
                planItem.Summary,
                planItem.HitRatePercent ?? 0m);
        }

        if (stock.NextDaySurgeCandidate)
        {
            return (
                "Güçlü Al",
                "bg-success",
                "StrongBuy",
                stock.NextDaySurgeSummary,
                stock.NextDaySurgeHitRatePercent);
        }

        if (stock.NextDayPlus2Candidate)
        {
            return (
                "Al",
                "bg-primary",
                "Buy",
                stock.NextDayPlus2Summary,
                stock.NextDayPlus2HitRatePercent);
        }

        if (stock.OpportunityCandidate)
        {
            return (
                stock.OpportunityStrong ? "Güçlü Al" : "Al",
                stock.OpportunityStrong ? "bg-success" : "bg-primary",
                stock.OpportunityStrong ? "StrongBuy" : "Buy",
                stock.OpportunitySummary,
                stock.OpportunityHitRatePercent);
        }

        return ("Bekle", "bg-secondary", "Hold", "Yarın planında aday değil.", 0m);
    }

    private static void AddReasons(List<string> lines, IReadOnlyList<string> reasons)
    {
        foreach (var r in reasons.Take(3))
        {
            if (string.IsNullOrWhiteSpace(r)) continue;
            lines.Add("• " + Trim(r, 100));
        }
    }

    private static string Trim(string s, int max) =>
        s.Length <= max ? s : s[..(max - 1)] + "…";

    private static string FormatBias(decimal v) =>
        v >= 0 ? $"+{v:N1}" : v.ToString("N1");
}
