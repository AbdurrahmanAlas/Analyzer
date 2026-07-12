using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Aynı gün kapanış önerisi — Sat/Güçlü Sat seyrek ve net şartlarda (yanlış alarm azaltır).
/// </summary>
public static class SameDayExitAdvisor
{
    public sealed record Advice(
        SignalRecommendation Recommendation,
        string Label,
        decimal UnrealizedPercent,
        string Summary);

    public static Advice Evaluate(
        decimal previousClose,
        StockPrice latest,
        decimal? sessionDayChangePercent)
    {
        if (previousClose <= 0 || latest.Close <= 0)
        {
            return new Advice(SignalRecommendation.Hold, "Tut", 0, "Giriş referansı yok.");
        }

        var pnl = sessionDayChangePercent ??
            Math.Round(((latest.Close - previousClose) / previousClose) * 100, 2);

        var range = latest.High - latest.Low;
        var closeInRange = range > 0
            ? (latest.Close - latest.Low) / range
            : 0.5m;

        var fadeFromHigh = latest.High > 0
            ? Math.Round(((latest.High - latest.Close) / latest.High) * 100, 2)
            : 0m;

        SignalRecommendation rec;
        string summary;

        // Güçlü Sat: net gün kaybı (sıkı eşik)
        if (pnl <= -4m)
        {
            rec = SignalRecommendation.StrongSell;
            summary = $"Gün %{pnl:N1} → kapanışa Güçlü Sat (sıkı eşik).";
        }
        // Sat: belirgin eksi veya sert zirve erimesi
        else if (pnl <= -2m)
        {
            rec = SignalRecommendation.Sell;
            summary = $"Gün %{pnl:N1} eksi → kapanış öncesi Sat.";
        }
        else if (pnl >= 2.5m && fadeFromHigh >= 4m && closeInRange <= 0.30m)
        {
            rec = SignalRecommendation.Sell;
            summary = $"Zirveden %{fadeFromHigh:N1} erime → kârı kilitle (Sat).";
        }
        else if (pnl >= 0m)
        {
            rec = SignalRecommendation.Hold;
            summary = pnl >= 2m
                ? $"Gün +%{pnl:N1} → Tut (kârı taşı)."
                : $"Gün nötr/artı (%{pnl:N1}) → Tut.";
        }
        else
        {
            // -2 < pnl < 0 : erken Sat yok (yanlış alarm azaltır)
            rec = SignalRecommendation.Hold;
            summary = $"Gün hafif eksi (%{pnl:N1}) → Tut; −2% altına inerse Sat.";
        }

        var label = rec switch
        {
            SignalRecommendation.StrongSell => "Güçlü Sat",
            SignalRecommendation.Sell => "Sat",
            _ => "Tut"
        };

        return new Advice(rec, label, pnl, summary);
    }
}
