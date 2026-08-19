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
        decimal? NextDayReturnPercent,
        decimal? TradableReturnPercent);

    public static Outcome Evaluate(
        SignalRecommendation sameDayRec,
        decimal signalClose,
        StockPrice? nextTradingBar)
    {
        if (nextTradingBar is null || signalClose <= 0 || nextTradingBar.Close <= 0)
        {
            return new Outcome("pending", "Sonuç bekleniyor", null, null);
        }

        var ret = Math.Round(((nextTradingBar.Close - signalClose) / signalClose) * 100m, 2);
        var entry = nextTradingBar.Open > 0 ? nextTradingBar.Open : nextTradingBar.Close;
        var tradableReturn = entry > 0
            ? Math.Round(((nextTradingBar.Close - entry) / entry) * 100m, 2)
            : (decimal?)null;

        if (sameDayRec is SignalRecommendation.Hold)
        {
            var direction = ret >= 0 ? "+" : string.Empty;
            return new Outcome("na", $"Sinyal yok · ertesi gün {direction}%{ret:N2}", ret, null);
        }

        if (sameDayRec is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
        {
            if (ret >= BuyHitThresholdPercent)
            {
                return new Outcome("hit", $"Tuttu · ertesi gün +%{ret:N2}", ret, tradableReturn);
            }

            return new Outcome("miss", $"Tutmadı · ertesi gün %{ret:N2}", ret, tradableReturn);
        }

        // Sat / Güçlü Sat — fiyat düştüyse tuttu
        if (ret <= SellHitThresholdPercent)
        {
            return new Outcome("hit", $"Tuttu · ertesi gün %{ret:N2}", ret, null);
        }

        return new Outcome("miss", $"Tutmadı · ertesi gün +%{ret:N2}", ret, null);
    }
}
