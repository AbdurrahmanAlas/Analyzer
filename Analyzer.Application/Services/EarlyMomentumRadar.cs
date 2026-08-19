using Analyzer.Application.Models;

namespace Analyzer.Application.Services;

/// <summary>
/// Seansın ilk bölümündeki güçlü hareketleri, kesin Al sinyalini beklemeden izleme listesine alır.
/// Radar bir işlem önerisi değildir; yanlış pozitifleri azaltmak için fiyat, trend ve hacim birlikte aranır.
/// </summary>
public static class EarlyMomentumRadar
{
    public sealed record Result(
        bool IsCandidate,
        bool IsStrong,
        int Score,
        decimal FromOpenPercent,
        decimal VolumePace,
        string Summary);

    public static Result Evaluate(StockAnalysisResult stock, DateTime? istanbulTime = null)
    {
        var now = istanbulTime ?? TimeZoneInfo.ConvertTimeBySystemTimeZoneId(
            DateTime.UtcNow,
            "Turkey Standard Time");
        var day = stock.SessionDayChangePercent ?? 0m;
        var open = stock.SessionOpenPrice ?? 0m;
        var fromOpen = open > 0
            ? Math.Round((stock.Close - open) / open * 100m, 2)
            : day;

        if (!stock.IsTodayBar || now.TimeOfDay < new TimeSpan(10, 5, 0) ||
            now.TimeOfDay > new TimeSpan(13, 30, 0))
        {
            return Empty(fromOpen);
        }

        // +%6 sonrası erken keşif değil, hareketin peşinden koşma riski baskındır.
        // Radar, kesin Al katmanı değildir. İlk saatlerde büyük hareketleri
        // kaçırmamak için erken eşik ılımlı tutulur; +%5 üstünde ise peşinden
        // koşmayı engellemek için aday yine kapatılır.
        if (day < 0.30m || day > 5m || fromOpen < 0.05m)
        {
            return Empty(fromOpen);
        }

        var elapsedMinutes = Math.Clamp((decimal)(now.TimeOfDay - new TimeSpan(10, 0, 0)).TotalMinutes, 20m, 210m);
        var elapsedFraction = elapsedMinutes / 480m;
        var expectedVolume = stock.AverageVolume20 > 0
            ? stock.AverageVolume20 * elapsedFraction
            : 0m;
        var volumePace = expectedVolume > 0 && stock.LiveSessionVolume is > 0
            ? Math.Round(stock.LiveSessionVolume.Value / expectedVolume, 2)
            : 0m;

        var trendSupport = stock.Close >= stock.Ema20 * 0.98m && stock.Ema20 >= stock.Ema50 * 0.97m;
        var momentumSupport = stock.Macd >= stock.MacdSignal || stock.Rsi is >= 48m and <= 72m;
        if (!trendSupport || !momentumSupport || stock.Score < 52)
        {
            return Empty(fromOpen, volumePace);
        }

        var score = 40;
        score += day >= 1.2m ? 12 : 7;
        score += fromOpen >= 0.6m ? 12 : 6;
        score += stock.Score >= 65 ? 12 : stock.Score >= 58 ? 7 : 3;
        score += stock.ShortHorizonScore >= 60 ? 8 : 3;
        score += volumePace >= 1.35m ? 14 : volumePace >= 0.8m ? 8 : volumePace > 0 ? 2 : 0;
        score = Math.Clamp(score, 0, 92);

        var candidate = score >= 60 && (volumePace == 0m || volumePace >= 0.45m);
        var strong = candidate && score >= 78 && volumePace >= 1.1m && day <= 4.5m;
        var paceText = volumePace > 0 ? $"hacim temposu {volumePace:N1}x" : "hacim verisi sınırlı";
        var summary = candidate
            ? $"Erken hareket: gün +%{day:N2}, açılıştan +%{fromOpen:N2}, {paceText}. Erken momentum skoru {score}/100 (yön, açılış ivmesi, hacim, RSI/MACD ve trend); olasılık veya %10 hedefi değildir. Al değil; geri çekilmede teyit bekle."
            : string.Empty;

        return new Result(candidate, strong, score, fromOpen, volumePace, summary);
    }

    private static Result Empty(decimal fromOpen, decimal volumePace = 0m) =>
        new(false, false, 0, fromOpen, volumePace, string.Empty);
}
