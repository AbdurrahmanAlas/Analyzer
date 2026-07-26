using Analyzer.Application.Models;
using Analyzer.Domain.Enums;

namespace Analyzer.Application.Services;

/// <summary>
/// Sadece katılım. Bugün kontrol → yarın (sonraki işlem günü) Al / Sat.
/// </summary>
public static class DailyTradePlanBuilder
{
    public const string BuyTime = "10:15";
    public const string AbsoluteLatestExit = "16:00";

    public static DailyTradePlan Build(
        IReadOnlyList<StockAnalysisResult> results,
        bool isSessionOpen)
    {
        // Her zaman sonraki işlem günü — bugün bak, yarın (veya Pazartesi) al
        var tradeDate = ResolveTomorrowTradeDate();
        var now = BistMarketHours.GetIstanbulNow();
        var mode = ResolveMode(now, isSessionOpen);
        var compliant = results.Where(r => r.ParticipationCompliance.IsCompliant).ToList();
        var tradeDateText = tradeDate.ToString("dd.MM.yyyy dddd",
            new System.Globalization.CultureInfo("tr-TR"));

        var buys = new List<DailyTradePlanItem>();

        foreach (var x in compliant
            .Where(r => r.NextDaySurgeCandidate)
            .OrderByDescending(r => r.NextDaySurgeHitRatePercent)
            .ThenByDescending(r => r.NextDaySurgeConfidence))
        {
            var sellAt = ResolveSellTime(
                tier: 5,
                confidence: x.NextDaySurgeConfidence,
                hitRate: x.NextDaySurgeHitRatePercent,
                strong: true);
            buys.Add(ToItem(
                x, "Güçlü Al", "bg-success", "Yarın ≥+%5",
                x.NextDaySurgeSummary, x.NextDaySurgeHitRatePercent, x.NextDaySurgeConfidence,
                sellAt, "tone-strong", tier: 5, strong: true));
        }

        foreach (var x in compliant
            .Where(r => r.NextDayPlus2Candidate)
            .OrderByDescending(r => r.NextDayPlus2HitRatePercent)
            .ThenByDescending(r => r.NextDayPlus2Confidence))
        {
            if (buys.Any(b => b.Symbol == x.Symbol))
            {
                continue;
            }

            var sellAt = ResolveSellTime(
                tier: 1,
                confidence: x.NextDayPlus2Confidence,
                hitRate: x.NextDayPlus2HitRatePercent,
                strong: false);
            buys.Add(ToItem(
                x, "Al", "bg-primary", "Yarın ≥+%1",
                x.NextDayPlus2Summary, x.NextDayPlus2HitRatePercent, x.NextDayPlus2Confidence,
                sellAt, "tone-al", tier: 1, strong: false));
        }

        // Seans açıkken “aynı gün” sinyalini yarına yazma — sadece akşam / hafta sonu hazırlık
        if (!isSessionOpen)
        {
            foreach (var x in compliant
                .Where(r => r.SameDayRecommendation is SignalRecommendation.Buy
                    or SignalRecommendation.StrongBuy)
                .Where(r => r.SameDayHitRatePercent >= SameDayExitAdvisor.MinHistoricalHitRatePercent)
                .OrderByDescending(r => r.SameDayHitRatePercent)
                .ThenBy(r => TechnicalScoreEngine.GetRecommendationSortRank(r.SameDayRecommendation)))
            {
                if (buys.Any(b => b.Symbol == x.Symbol))
                {
                    continue;
                }

                var strong = x.SameDayRecommendation == SignalRecommendation.StrongBuy;
                var sellAt = ResolveSellTime(
                    tier: 0,
                    confidence: strong ? 88 : 75,
                    hitRate: x.SameDayHitRatePercent,
                    strong: strong);
                buys.Add(ToItem(
                    x,
                    strong ? "Güçlü Al" : "Al",
                    strong ? "bg-success" : "bg-primary",
                    "Yarın",
                    x.SameDaySummary,
                    x.SameDayHitRatePercent > 0 ? x.SameDayHitRatePercent : null,
                    null,
                    sellAt,
                    strong ? "tone-strong" : "tone-al",
                    tier: 0,
                    strong: strong));
            }
        }

        var planBuys = buys.Take(8).ToList();
        var sellTimes = planBuys.Select(b => b.SellAt).Distinct().OrderBy(t => t).ToList();
        var rangeText = sellTimes.Count == 0
            ? "—"
            : sellTimes.Count == 1
                ? sellTimes[0]
                : $"{sellTimes.First()} – {sellTimes.Last()}";

        return new DailyTradePlan
        {
            TradeDateText = tradeDateText,
            BuyTimeText = BuyTime,
            SellTimeRangeText = rangeText,
            HardExitTimeText = AbsoluteLatestExit,
            CheckpointTimes = Array.Empty<string>(),
            ModeLabel = mode,
            Summary = planBuys.Count == 0
                ? $"Bugün kontrol · yarın ({tradeDate:dd.MM.yyyy}) Al adayı yok"
                : $"Bugün kontrol · yarın {tradeDate:dd.MM.yyyy} · {planBuys.Count} aday · {BuyTime} Al · Sat: {rangeText}",
            Steps = Array.Empty<string>(),
            Buys = planBuys
        };
    }

    /// <summary>Bugün bakılan planın işlem günü = bir sonraki BIST seansı (yarın / Pazartesi).</summary>
    public static DateTime ResolveTomorrowTradeDate(DateTime? istanbulTime = null)
    {
        var now = istanbulTime ?? BistMarketHours.GetIstanbulNow();
        return BistMarketHours.AddTradingDays(now.Date, 1);
    }

    public static MorningOneShotChecklist BuildMorningChecklist(DailyTradePlan plan)
    {
        var items = plan.Buys.Select(b => new MorningAlarmItem
        {
            Symbol = b.Symbol,
            Name = b.Name,
            SignalText = b.SignalText,
            BuyAt = b.BuyAt,
            SellAt = b.SellAt,
            ExpectedGainText = b.ExpectedGainText,
            HitRateText = b.HitRateText,
            Line = $"{b.Symbol}: {b.BuyAt} Al → {b.SellAt} Sat · {b.ExpectedGainText} · isabet {b.HitRateText}"
        }).ToList();

        var symbols = items.Select(i => i.Symbol).ToList();
        var buySummary = items.Count == 0
            ? $"Yarın {plan.BuyTimeText}: alınacak hisse yok"
            : $"Yarın {plan.BuyTimeText} Al → {string.Join(", ", symbols)}";

        var copyLines = new List<string>
        {
            $"Katılım plan · {plan.TradeDateText}",
            buySummary,
            "—"
        };
        copyLines.AddRange(items.Select(i => i.Line));
        copyLines.Add($"En geç {plan.HardExitTimeText}. Tahmin garanti değil.");

        return new MorningOneShotChecklist
        {
            TradeDateText = plan.TradeDateText,
            Headline = "Bugün kontrol · yarın Al → Sat saatinde çık.",
            BuyTimeText = plan.BuyTimeText,
            BuySummary = buySummary,
            HardExitTimeText = plan.HardExitTimeText,
            CopyText = string.Join(Environment.NewLine, copyLines),
            Items = items
        };
    }

    public static IReadOnlyList<ParticipationBoardRow> BuildParticipationBoard(
        IReadOnlyList<StockAnalysisResult> results,
        DailyTradePlan plan)
    {
        var planMap = plan.Buys.ToDictionary(b => b.Symbol, StringComparer.OrdinalIgnoreCase);

        return results
            .Where(r => r.ParticipationCompliance.IsCompliant)
            .OrderByDescending(r => planMap.ContainsKey(r.Symbol))
            .ThenBy(r => TechnicalScoreEngine.GetRecommendationSortRank(r.SameDayRecommendation))
            .ThenByDescending(r => r.SessionDayChangePercent ?? -999m)
            .ThenBy(r => r.Symbol)
            .Select(r =>
            {
                planMap.TryGetValue(r.Symbol, out var planItem);
                var day = r.SessionDayChangePercent ?? 0m;
                var tone = planItem is not null
                    ? planItem.RowTone
                    : day >= 1m ? "tone-up"
                    : day <= -1m ? "tone-down"
                    : "tone-neutral";

                var (gainText, hitText) = ResolveBoardMetrics(r, planItem, day);

                return new ParticipationBoardRow
                {
                    Symbol = r.Symbol,
                    Name = r.Name,
                    Sector = r.Sector,
                    Close = r.Close,
                    SessionDayChangePercent = r.SessionDayChangePercent,
                    SameDayText = r.SameDayLabel,
                    SameDayBadge = IndexBadge(r.SameDayRecommendation),
                    PlanBuyAt = planItem?.BuyAt ?? string.Empty,
                    PlanSellAt = planItem?.SellAt ?? string.Empty,
                    ExpectedGainText = gainText,
                    HitRateText = hitText,
                    InDailyPlan = planItem is not null,
                    ToneClass = tone
                };
            })
            .ToList();
    }

    /// <summary>
    /// Plan adayları: gerçek metrik. Yeşil (gün ≥+%1) izleme satırları: ölçülen varsa o, yoksa yumuşak izleme tahmini.
    /// </summary>
    private static (string GainText, string HitText) ResolveBoardMetrics(
        StockAnalysisResult r,
        DailyTradePlanItem? planItem,
        decimal dayPct)
    {
        if (planItem is not null)
        {
            return (planItem.ExpectedGainText, planItem.HitRateText);
        }

        if (r.NextDaySurgeCandidate && r.NextDaySurgeHitRatePercent > 0)
        {
            var g = EstimateExpectedGain(5, true, r.NextDaySurgeHitRatePercent, r.NextDaySurgeConfidence);
            return (g.Text, $"%{r.NextDaySurgeHitRatePercent:N0}");
        }

        if (r.NextDayPlus2Candidate && r.NextDayPlus2HitRatePercent > 0)
        {
            var g = EstimateExpectedGain(1, false, r.NextDayPlus2HitRatePercent, r.NextDayPlus2Confidence);
            return (g.Text, $"%{r.NextDayPlus2HitRatePercent:N0}");
        }

        if (r.SameDayHitRatePercent > 0)
        {
            var strong = r.SameDayRecommendation == SignalRecommendation.StrongBuy;
            var g = EstimateExpectedGain(0, strong, r.SameDayHitRatePercent, null);
            return (g.Text, $"%{r.SameDayHitRatePercent:N0}");
        }

        // Yeşil satırlar: Al değil ama gün yükselişte — izleme tahmini (Alış/Satış yok)
        if (dayPct >= 1m)
        {
            var mid = dayPct >= 2.5m ? 0.5m
                : dayPct >= 1.8m ? 0.7m
                : 1.0m;
            mid = Math.Round(mid, 1);

            // Skor + gün gücü → yumuşak isabet bandı (plan eşiği değil)
            var softHit = Math.Clamp(
                Math.Round(48m + (r.Score - 50m) * 0.35m + dayPct * 1.5m, 0),
                48m,
                72m);

            return ($"≈ +%{mid:N1}", $"~%{softHit:N0}");
        }

        return (string.Empty, string.Empty);
    }

    /// <summary>
    /// Hisse bazlı satış saati — güç / isabet arttıkça daha geç (en geç 16:00).
    /// </summary>
    public static string ResolveSellTime(int tier, int confidence, decimal? hitRate, bool strong)
    {
        var score = confidence;
        if (hitRate is >= 85m) score += 8;
        else if (hitRate is >= 75m) score += 4;

        if (tier >= 5 || (strong && tier == 0))
        {
            if (score >= 90) return "15:30";
            if (score >= 82) return "15:00";
            if (score >= 75) return "14:30";
            return "14:00";
        }

        if (tier == 1)
        {
            if (score >= 88) return "14:30";
            if (score >= 80) return "14:00";
            if (score >= 74) return "13:30";
            return "13:00";
        }

        if (strong) return "15:00";
        if (score >= 80) return "14:00";
        return "13:15";
    }

    /// <summary>
    /// Tahmini getiri aralığı (model tahmini). Garanti / yatırım tavsiyesi değildir.
    /// </summary>
    public static (decimal Mid, decimal Low, decimal High, string Text, string RangeText) EstimateExpectedGain(
        int tier,
        bool strong,
        decimal? hitRate,
        int? confidence)
    {
        decimal low;
        decimal high;
        decimal mid;

        if (tier >= 5)
        {
            var boost = ((hitRate ?? 70m) - 70m) * 0.04m;
            mid = Math.Round(4.0m + boost + ((confidence ?? 75) - 75) * 0.02m, 1);
            mid = Math.Clamp(mid, 3.0m, 5.5m);
            low = Math.Round(mid - 1.2m, 1);
            high = Math.Round(Math.Min(6.5m, mid + 1.0m), 1);
        }
        else if (tier == 1)
        {
            var boost = ((hitRate ?? 70m) - 70m) * 0.025m;
            mid = Math.Round(1.2m + boost, 1);
            mid = Math.Clamp(mid, 0.9m, 2.2m);
            low = Math.Round(Math.Max(0.5m, mid - 0.5m), 1);
            high = Math.Round(mid + 0.7m, 1);
        }
        else if (strong)
        {
            mid = 1.6m;
            low = 0.9m;
            high = 2.5m;
        }
        else
        {
            mid = 1.0m;
            low = 0.5m;
            high = 1.8m;
        }

        return (mid, low, high, $"≈ +%{mid:N1}", $"+%{low:N1} … +%{high:N1}");
    }

    private static string IndexBadge(SignalRecommendation rec) => rec switch
    {
        SignalRecommendation.StrongBuy => "bg-success",
        SignalRecommendation.Buy => "bg-primary",
        SignalRecommendation.Sell => "bg-warning text-dark",
        SignalRecommendation.StrongSell => "bg-danger",
        _ => "bg-secondary"
    };

    private static string ResolveMode(DateTime istanbulNow, bool isSessionOpen)
    {
        if (isSessionOpen) return "Yarın planı · seans içi hazırlık";
        if (istanbulNow.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            return "Yarın planı · hafta sonu";
        if (istanbulNow.TimeOfDay < TimeSpan.FromHours(10))
            return "Yarın planı · seans öncesi";
        return "Yarın planı · seans sonrası";
    }

    private static DailyTradePlanItem ToItem(
        StockAnalysisResult x,
        string signalText,
        string badge,
        string source,
        string summary,
        decimal? hitRate,
        int? confidence,
        string sellAt,
        string tone,
        int tier,
        bool strong)
    {
        var gain = EstimateExpectedGain(tier, strong, hitRate, confidence);
        var hitText = FormatHitRateText(hitRate, strong, tier);
        return new DailyTradePlanItem
        {
            Symbol = x.Symbol,
            Name = x.Name,
            Sector = x.Sector,
            Close = x.Close,
            SignalText = signalText,
            SignalBadge = badge,
            Source = source,
            BuyAt = BuyTime,
            SellAt = sellAt,
            AlarmText = $"Alarm: {sellAt}",
            SellPlan = $"{BuyTime} Al → {sellAt} Sat",
            Summary = summary,
            HitRatePercent = hitRate,
            HitRateText = hitText,
            Confidence = confidence,
            ExpectedGainPercent = gain.Mid,
            ExpectedGainText = gain.Text,
            ExpectedGainRangeText = gain.RangeText,
            RowTone = tone
        };
    }

    private static string FormatHitRateText(decimal? hitRate, bool strong, int tier)
    {
        if (hitRate is decimal h && h > 0)
        {
            return $"%{h:N0}";
        }

        return "—";
    }
}
