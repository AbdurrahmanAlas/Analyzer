using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Geçmiş gün tahmini: Al/Sat tuttu mu? (sonraki işlem günü kapanışına göre)
/// </summary>
public static class PredictionOutcomeEvaluator
{
    public const decimal BuyHitThresholdPercent = 0.3m;
    public const decimal SellHitThresholdPercent = -0.3m;

    public sealed record Outcome(
        string Code,
        string Text,
        decimal? NextDayReturnPercent);

    public static Outcome Evaluate(
        SignalRecommendation sameDayRec,
        decimal signalClose,
        StockPrice? nextTradingBar)
    {
        if (sameDayRec is SignalRecommendation.Hold)
        {
            return new Outcome("na", "Bekle · ölçülmez", null);
        }

        if (nextTradingBar is null || signalClose <= 0 || nextTradingBar.Close <= 0)
        {
            return new Outcome("pending", "Sonuç bekleniyor", null);
        }

        var ret = Math.Round(((nextTradingBar.Close - signalClose) / signalClose) * 100m, 2);

        if (sameDayRec is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
        {
            if (ret >= BuyHitThresholdPercent)
            {
                return new Outcome("hit", $"Tuttu · ertesi gün %{ret:N2}", ret);
            }

            return new Outcome("miss", $"Tutmadı · ertesi gün %{ret:N2}", ret);
        }

        // Sat / Güçlü Sat — fiyat düştüyse tuttu
        if (ret <= SellHitThresholdPercent)
        {
            return new Outcome("hit", $"Tuttu · ertesi gün %{ret:N2}", ret);
        }

        return new Outcome("miss", $"Tutmadı · ertesi gün %{ret:N2}", ret);
    }
}
