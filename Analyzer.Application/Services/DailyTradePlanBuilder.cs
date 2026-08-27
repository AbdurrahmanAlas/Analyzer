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
            .Where(r => ValidatedSignalGate.Evaluate(
                r.NextDaySurgeHitRatePercent,
                r.NextDaySurgeSampleCount).IsVerified)
            .OrderByDescending(r => r.NextDaySurgeHitRatePercent)
            .ThenByDescending(r => r.NextDaySurgeConfidence))
        {
            var evidence = ValidatedSignalGate.Evaluate(
                x.NextDaySurgeHitRatePercent,
                x.NextDaySurgeSampleCount);
            var sellAt = ResolveSellTime(
                tier: 5,
                confidence: x.NextDaySurgeConfidence,
                hitRate: x.NextDaySurgeHitRatePercent,
                strong: evidence.IsStrong);
            buys.Add(ToItem(
                x, evidence.IsStrong ? "Güçlü Al" : "Al", evidence.IsStrong ? "bg-success" : "bg-primary", "Yarın doğrulanmış kurulum",
                $"{evidence.Summary} {x.NextDaySurgeSummary}", x.NextDaySurgeHitRatePercent, x.NextDaySurgeConfidence,
                sellAt, evidence.IsStrong ? "tone-strong" : "tone-al", tier: 5, strong: evidence.IsStrong));
        }

        foreach (var x in compliant
            .Where(r => ValidatedSignalGate.Evaluate(
                r.NextDayPlus2HitRatePercent,
                r.NextDayPlus2SampleCount).IsVerified)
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

        // Aynı gün verisini yarın planına ancak ortak doğrulama kapısından geçerse ekle.
        foreach (var x in compliant
            .Where(r => r.SameDayRecommendation is SignalRecommendation.Buy
                or SignalRecommendation.StrongBuy)
            .Where(r => ValidatedSignalGate.Evaluate(
                r.SameDayHitRatePercent,
                r.SameDayHitSampleCount).IsVerified)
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
                hitRate: x.SameDayHitRatePercent > 0 ? x.SameDayHitRatePercent : null,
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

        var planBuys = TakeDiverseBySector(
            buys,
            15,
            x => x.Sector);

        var opportunityBuys = TakeDiverseBySector(
            compliant
                .Where(x => !planBuys.Any(b => b.Symbol == x.Symbol))
                .Where(x => x.RiskyBuyCandidate || x.OpportunityCandidate || x.NextDayPlus2Candidate || x.NextDaySurgeCandidate)
                .OrderByDescending(x => x.OpportunityStrong)
                .ThenByDescending(x => x.NextDaySurgeCandidate)
                .ThenByDescending(x => x.NextDayPlus2Candidate)
                .ThenByDescending(x => x.RiskyBuyCandidate)
                .ThenByDescending(x => x.Score)
                .ThenByDescending(x => x.ShortHorizonScore)
                .ThenByDescending(x => x.SessionDayChangePercent ?? -999m)
                .Select(x =>
                {
                    decimal? hitRate =
                        x.OpportunityHitRatePercent > 0 ? x.OpportunityHitRatePercent :
                        x.NextDaySurgeHitRatePercent > 0 ? x.NextDaySurgeHitRatePercent :
                        x.NextDayPlus2HitRatePercent > 0 ? x.NextDayPlus2HitRatePercent :
                        x.SameDayHitRatePercent > 0 ? x.SameDayHitRatePercent : null;

                    var confidence =
                        x.OpportunityConfidence > 0 ? x.OpportunityConfidence :
                        x.NextDaySurgeConfidence > 0 ? x.NextDaySurgeConfidence :
                        x.NextDayPlus2Confidence > 0 ? x.NextDayPlus2Confidence :
                        x.SameDayHitSampleCount > 0 ? 62 : 55;

                    var strong = x.OpportunityStrong || x.NextDaySurgeCandidate || x.NextDayPlus2Candidate;
                    var signalText = x.OpportunityStrong || x.NextDaySurgeCandidate
                        ? "Güçlü Al"
                        : x.NextDayPlus2Candidate
                            ? "Al"
                            : x.RiskyBuyLabel.Contains("Güçlü", StringComparison.OrdinalIgnoreCase)
                                ? "Güçlü Al"
                                : "Riskli Al";
                    var badge = signalText.Contains("Güçlü", StringComparison.OrdinalIgnoreCase)
                        ? "bg-success"
                        : signalText == "Al"
                            ? "bg-primary"
                            : "bg-warning text-dark";
                    var sellAt = ResolveSellTime(
                        tier: strong ? 1 : 0,
                        confidence: confidence,
                        hitRate: hitRate,
                        strong: strong);

                    return ToItem(
                        x,
                        signalText,
                        badge,
                        x.NextDaySurgeCandidate ? "Yarın ≥+%5 / momentum" :
                        x.NextDayPlus2Candidate ? "Yarın ≥+%1 / teyitli fırsat" :
                        x.OpportunityStrong ? "Fırsat modu · güçlü" :
                        x.RiskyBuyCandidate ? "Riskli fırsat · erken aday" :
                        "Fırsat",
                        x.OpportunitySummary.Length > 0 ? x.OpportunitySummary :
                        x.NextDayPlus2Summary.Length > 0 ? x.NextDayPlus2Summary :
                        x.NextDaySurgeSummary.Length > 0 ? x.NextDaySurgeSummary :
                        x.RiskyBuySummary,
                        hitRate,
                        confidence,
                        sellAt,
                        strong ? "tone-strong" : "tone-opportunity",
                        tier: strong ? 1 : 0,
                        strong: strong);
                })
                .ToList(),
            8,
            x => x.Sector);

        // Aynı katı eşiği bütün yarın adaylarında uygula.
        planBuys = planBuys
            .Where(b => (b.HitRatePercent ?? 0m) >= ValidatedSignalGate.MinimumHitRatePercent)
            .OrderBy(b => GetSignalTextSortRank(b.SignalText))
            .ThenByDescending(b => b.HitRatePercent ?? 0m)
            .ThenBy(b => b.Symbol)
            .Take(10)
            .ToList();
        // Küçük örneklerde şişen oranları ayıklamak için geçmiş isabetin yanı
        // sıra Wilson alt sınırı ve teknik teyit aranır. Kriter geçmezse boş kalır.
        var strongestBuys = BuildStrongestBuys(compliant);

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
                ? $"Yarın ({tradeDate:dd.MM.yyyy}) · doğrulanmış Al adayı yok · işlem yok"
                : $"Yarın {tradeDate:dd.MM.yyyy} · {planBuys.Count} doğrulanmış aday · {BuyTime} teyit · Sat: {rangeText}",
            Steps = Array.Empty<string>(),
            Buys = planBuys,
            OpportunityBuys = opportunityBuys,
            StrongestBuys = strongestBuys,
            StrongestBuySummary = strongestBuys.Count == 0
                ? "En Güçlü Al için yeterli doğrulama yok · zorla aday eklenmedi."
                : $"En Güçlü Al: {strongestBuys.Count} aday · geçmiş kanıt ve teknik teyit birlikte geçti.",
            OpportunitySummary = opportunityBuys.Count == 0
                ? "Gevşek fırsat sinyalleri bugün yok."
                : $"Gevşek fırsat listesi: {opportunityBuys.Count} aday."
        };
    }

    private static List<DailyTradePlanItem> BuildStrongestBuys(
        IReadOnlyList<StockAnalysisResult> compliant)
    {
        var items = compliant
            .Where(x => !x.ProfitChainSuggestSell)
            .Where(x => x.Score >= TechnicalScoreEngine.StrongBuyMinimumScore)
            .Where(x => x.ShortHorizonRecommendation is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
            .Where(x => x.Close > x.Ema50 && x.Close > x.Ema200 && x.Macd > x.MacdSignal)
            .Where(x => x.Rsi >= 45m && x.Rsi <= 66m && x.VolumeChangePercent >= 0m)
            .Where(x => (x.SessionDayChangePercent ?? 0m) is >= -0.75m and <= 2.2m)
            .Select(x =>
            {
                var nextDayGate = ValidatedSignalGate.Evaluate(
                    x.NextDayPlus2HitRatePercent, x.NextDayPlus2SampleCount);
                var sameDayGate = ValidatedSignalGate.Evaluate(
                    x.SameDayHitRatePercent, x.SameDayHitSampleCount);
                var nextDayEvidence = nextDayGate.IsStrong;
                var sameDayEvidence = x.SameDayRecommendation == SignalRecommendation.StrongBuy && sameDayGate.IsStrong;

                if (!nextDayEvidence && !sameDayEvidence)
                {
                    return null;
                }

                var useNextDay = nextDayEvidence &&
                    (!sameDayEvidence || x.NextDayPlus2HitRatePercent >= x.SameDayHitRatePercent);
                var hitRate = useNextDay ? x.NextDayPlus2HitRatePercent : x.SameDayHitRatePercent;
                var sampleCount = useNextDay ? x.NextDayPlus2SampleCount : x.SameDayHitSampleCount;
                var lowerBound = ValidatedSignalGate.WilsonLowerBoundPercent(hitRate, sampleCount);
                var sellAt = ResolveSellTime(5, 90, hitRate, strong: true);

                return ToItem(
                    x,
                    "En Güçlü Al",
                    "bg-success",
                    useNextDay ? "Yarın ≥+%1 · en sıkı filtre" : "Günlük Güçlü Al · en sıkı filtre",
                    $"Geçmiş isabet %{hitRate:N0} ({sampleCount} örnek) · temkinli alt sınır %{lowerBound:N0} · " +
                    "EMA50/200 üstü, MACD pozitif, hacim teyidi.",
                    hitRate,
                    90,
                    sellAt,
                    "tone-strong",
                    tier: 5,
                    strong: true);
            })
            .Where(x => x is not null)
            .Cast<DailyTradePlanItem>()
            .OrderByDescending(x => x.HitRatePercent ?? 0m)
            .ThenBy(x => x.Symbol)
            .Take(10)
            .ToList();

        return TakeDiverseBySector(items, 5, x => x.Sector);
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

        foreach (var b in plan.OpportunityBuys)
        {
            if (items.Any(i => string.Equals(i.Symbol, b.Symbol, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            items.Add(new MorningAlarmItem
            {
                Symbol = b.Symbol,
                Name = b.Name,
                SignalText = b.SignalText,
                BuyAt = b.BuyAt,
                SellAt = b.SellAt,
                ExpectedGainText = b.ExpectedGainText,
                HitRateText = b.HitRateText,
                Line = $"[Fırsat] {b.Symbol}: {b.BuyAt} Al → {b.SellAt} Sat · {b.ExpectedGainText} · isabet {b.HitRateText}"
            });
        }

        var symbols = items.Select(i => i.Symbol).ToList();
        var buySummary = items.Count == 0
            ? $"Yarın {plan.BuyTimeText}: alınacak hisse yok (sıkı + fırsat)"
            : $"Yarın {plan.BuyTimeText} · {items.Count} aday → {string.Join(", ", symbols)}";

        var copyLines = new List<string>
        {
            $"Katılım plan · {plan.TradeDateText}",
            buySummary,
            "Sıkı Al + Fırsat Al/Güçlü Al (fırsat = daha riskli)",
            "—"
        };
        copyLines.AddRange(items.Select(i => i.Line));
        copyLines.Add($"En geç {plan.HardExitTimeText}. Tahmin garanti değil.");

        return new MorningOneShotChecklist
        {
            TradeDateText = plan.TradeDateText,
            Headline = "Bugün kontrol · yarın Al. Yeşil + Bekle = peşinden koşma (Al değil).",
            BuyTimeText = plan.BuyTimeText,
            BuySummary = buySummary,
            HardExitTimeText = plan.HardExitTimeText,
            CopyText = string.Join(Environment.NewLine, copyLines),
            Items = items
        };
    }

    public static IReadOnlyList<ParticipationBoardRow> BuildParticipationBoard(
        IReadOnlyList<StockAnalysisResult> results,
        DailyTradePlan plan,
        MacroNewsImpact? macroNews = null,
        string intradayPlanMode = "today")
    {
        var planMap = plan.Buys.ToDictionary(b => b.Symbol, StringComparer.OrdinalIgnoreCase);
        var oppMap = plan.OpportunityBuys.ToDictionary(b => b.Symbol, StringComparer.OrdinalIgnoreCase);

        var rows = results
            .Where(r => r.ParticipationCompliance.IsCompliant)
            .Select(r =>
            {
                planMap.TryGetValue(r.Symbol, out var planItem);
                oppMap.TryGetValue(r.Symbol, out var oppItem);
                var active = planItem ?? oppItem;
                var day = r.SessionDayChangePercent ?? 0m;

                var (gainText, hitText) = ResolveBoardMetrics(r, active, day);
                // Kapanış +%1/+%2 etiketi yalnız aynı tahmin aralığı gerçekten
                // hedefe ulaşabiliyorsa görünür. Böylece negatif günde kalan bir
                // hissenin yanlışlıkla "+%1 adayı" diye listelenmesi engellenir.
                var displayedCloseCandidate = r.RiskyBuyCandidate && IsProjectedCloseCandidate(r);
                var eod = ResolveEodForecast(r, displayedCloseCandidate);
                var tomorrowForecast = TomorrowCloseForecastAdvisor.Evaluate(r, macroNews);
                // Canlı aynı gün sinyali (Bugün kontrol)
                var isRiskOnly = r.SameDayRecommendation is SignalRecommendation.Sell or SignalRecommendation.StrongSell;
                // Kullanıcı karar listesini Al/Sat olarak görür. Bu, kısa satış önerisi
                // değildir; Sat, eldeki pozisyon için risk/çıkış uyarısıdır.
                var liveText = isRiskOnly
                    ? (r.SameDayRecommendation == SignalRecommendation.StrongSell ? "Güçlü Sat" : "Sat")
                    : r.SameDayLabel;
                var liveBadge = isRiskOnly ? "bg-warning text-dark" : IndexBadge(r.SameDayRecommendation);

                // Yarın planı sinyali (Yarın kontrol)
                string planText;
                string planBadge;
                if (planItem is not null)
                {
                    planText = planItem.SignalText;
                    planBadge = planItem.SignalBadge;
                }
                else if (oppItem is not null)
                {
                    planText = oppItem.SignalText;
                    planBadge = oppItem.SignalBadge;
                }
                else if (day >= 3m && r.SameDayRecommendation is SignalRecommendation.Hold
                         or SignalRecommendation.Sell or SignalRecommendation.StrongSell)
                {
                    planText = "İzle · Al değil";
                    planBadge = "bg-secondary";
                }
                else if (day >= 1m && r.SameDayRecommendation == SignalRecommendation.Hold)
                {
                    planText = "İzle";
                    planBadge = "bg-secondary";
                }
                else
                {
                    planText = liveText;
                    planBadge = liveBadge;
                }

                // Satır rengi: Güçlü Al her zaman yeşil ton
                string tone;
                if (r.SameDayRecommendation == SignalRecommendation.StrongBuy ||
                    (planItem?.SignalText.Contains("Güçlü Al", StringComparison.Ordinal) ?? false) ||
                    (oppItem?.SignalText.Contains("Güçlü Al", StringComparison.Ordinal) ?? false))
                {
                    tone = "tone-strong";
                }
                else if (planItem is not null)
                {
                    tone = planItem.RowTone;
                }
                else if (oppItem is not null)
                {
                    tone = "tone-opportunity";
                }
                else if (r.SameDayRecommendation == SignalRecommendation.Buy)
                {
                    tone = "tone-al";
                }
                else if (day >= 1m)
                {
                    tone = "tone-up";
                }
                else if (day <= -1m)
                {
                    tone = "tone-down";
                }
                else
                {
                    tone = "tone-neutral";
                }

                var timing = ResolveTodayTiming(r, intradayPlanMode);
                var row = new ParticipationBoardRow
                {
                    Symbol = r.Symbol,
                    Name = r.Name,
                    Sector = r.Sector,
                    Open = r.Open,
                    Close = r.Close,
                    SessionOpenPrice = r.SessionOpenPrice,
                    High = r.High,
                    Low = r.Low,
                    SessionDayChangePercent = r.SessionDayChangePercent,
                    SameDayText = liveText,
                    SameDayBadge = liveBadge,
                    SameDayDecision = r.SameDayRecommendation.ToString(),
                    RiskyBuyCandidate = r.RiskyBuyCandidate &&
                        (!IsCloseTargetLabel(r.RiskyBuyLabel) || displayedCloseCandidate),
                    // Adayın ne olduğunu koru: +%1, +%2 ve erken hareket
                    // birbirinden farklı filtrelerdir. Önceden +%1 adayları
                    // ekranda yanlışlıkla "Erken hareket radarı" diye
                    // etiketleniyor, bu da kullanıcının hangi listeye neden
                    // girdiğini belirsizleştiriyordu.
                    RiskyBuyLabel = r.RiskyBuyCandidate &&
                        (!IsCloseTargetLabel(r.RiskyBuyLabel) || displayedCloseCandidate)
                        ? r.RiskyBuyLabel
                        : string.Empty,
                    RiskyBuyNote = r.RiskyBuySummary,
                    TenPercentRadarCandidate = r.TenPercentRadarCandidate,
                    TenPercentRadarScore = r.TenPercentRadarScore,
                    TenPercentRadarNote = r.TenPercentRadarSummary,
                    NextSessionPlus2Candidate = r.NextDayPlus2Candidate,
                    NextSessionPlus2Confidence = r.NextDayPlus2Confidence,
                    NextSessionPlus2HitRatePercent = r.NextDayPlus2HitRatePercent,
                    NextSessionPlus2SampleCount = r.NextDayPlus2SampleCount,
                    PlanSignalText = planText,
                    PlanSignalBadge = planBadge,
                    PlanBuyAt = active?.BuyAt ?? string.Empty,
                    PlanSellAt = active?.SellAt ?? string.Empty,
                    TodayBuyAt = timing.BuyAt,
                    TodaySellAt = timing.SellAt,
                    TodayTimingNote = timing.Note,
                    TodayTimingConfirmed = timing.Confirmed,
                    EodForecastText = eod.Text,
                    EodCloseEstimateText = eod.CloseEstimateText,
                    EodForecastNote = eod.Note,
                    EodForecastTone = eod.Tone,
                    TomorrowSignalText = IndexModelText(tomorrowForecast.Recommendation),
                    TomorrowSignalBadge = IndexBadge(tomorrowForecast.Recommendation),
                    TomorrowCloseEstimateText = tomorrowForecast.CloseEstimateText,
                    TomorrowForecastText = tomorrowForecast.MoveText,
                    TomorrowConfidence = tomorrowForecast.Confidence,
                    TomorrowForecastNote = tomorrowForecast.Note,
                    TomorrowBuyAt = tomorrowForecast.BuyAt,
                    TomorrowSellAt = tomorrowForecast.SellAt,
                    ExpectedGainText = gainText,
                    HitRateText = hitText,
                    InDailyPlan = planItem is not null,
                    InOpportunityPlan = oppItem is not null && planItem is null,
                    ToneClass = tone,
                    PredictionOutcome = r.PredictionOutcome,
                    PredictionOutcomeText = r.PredictionOutcomeText,
                    ProfitChainZone = r.ProfitChainZone,
                    ProfitChainLabel = r.ProfitChainLabel,
                    ProfitChainSummary = r.ProfitChainSummary,
                    ProfitChainSuggestSell = r.ProfitChainSuggestSell,
                    ProfitChainTypicalPeakPercent = r.ProfitChainTypicalPeakPercent,
                    WhyLines = SignalWhyBuilder.Build(r, active, null)
                };
                FillBoardPeak(row, r);
                return row;
            })
            // Güçlü Al → Al → Sat → Bekle/İzle → Güçlü Sat
            .OrderBy(r => GetSignalTextSortRank(
                string.IsNullOrWhiteSpace(r.PlanSignalText) ? r.SameDayText : r.PlanSignalText))
            .ThenByDescending(r => r.InDailyPlan)
            .ThenByDescending(r => r.InOpportunityPlan)
            .ThenByDescending(r => r.SessionDayChangePercent ?? -999m)
            .ThenBy(r => r.Symbol)
            .ToList();

        return rows;
    }

    private static void FillBoardPeak(ParticipationBoardRow row, StockAnalysisResult r)
    {
        var peak = r.ProfitChainTypicalPeakPercent;
        var day = r.SessionDayChangePercent ?? 0m;
        var remaining = Math.Max(0m, Math.Round(peak - day, 1));
        var zone = r.ProfitChainZone ?? string.Empty;

        if (!r.IsTodayBar)
        {
            row.ActionText = r.SameDayLabel;
            row.PeakHint = peak > 0
                ? $"+%{peak:N1} sat sınırı (canlı bar bekleniyor)"
                : "—";
            if (r.SameDayRecommendation is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
            {
                row.ActionText = "AL";
                row.PeakHint = peak > 0
                    ? $"+%{peak:N1}'e kadar yer var — sonra sat"
                    : "Sat saatinde çık";
            }
            return;
        }

        if (r.ProfitChainSuggestSell || zone is "break" or "fade")
        {
            row.ActionText = "ÇIKIŞ İZLE";
            row.PeakHint = peak > 0
                ? $"+%{peak:N1} sonrası düşer — daha yükselmez"
                : "Zirve bölgesi — sat";
            row.ToneClass = "tone-down";
            return;
        }

        if (zone == "near")
        {
            row.ActionText = "ÇIKIŞ YAKIN";
            row.PeakHint = peak > 0
                ? $"Zirve +%{peak:N1} · az kaldı, orada sat"
                : "Zirveye yaklaştı";
            return;
        }

        if (r.SameDayRecommendation is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
        {
            if (r.SameDayLabel.Contains("Teyit Bekle", StringComparison.OrdinalIgnoreCase))
            {
                row.ActionText = "TEYİT BEKLE";
                row.PeakHint = "14:00 teyidi olmadan alım yok";
                return;
            }

            row.ActionText = r.SameDayRecommendation == SignalRecommendation.StrongBuy ? "AL" : "AL";
            row.PeakHint = peak > 0 && remaining > 0
                ? $"+%{peak:N1}'e kadar yer var — sonra sat"
                : (peak > 0 ? $"+%{peak:N1} sat sınırı" : "Sat saatinde çık");
            return;
        }

        row.ActionText = r.SameDayLabel;
        row.PeakHint = peak > 0
            ? $"+%{peak:N1} sat sınırı"
            : "—";
    }

    /// <summary>Güçlü Al → Al → Sat → Bekle → Güçlü Sat</summary>
    private static int GetSignalTextSortRank(string signalText)
    {
        if (string.IsNullOrWhiteSpace(signalText))
        {
            return 3;
        }

        if (signalText.Contains("Güçlü Al", StringComparison.OrdinalIgnoreCase)
            || signalText.Contains("Guclu Al", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (signalText.Contains("Güçlü Sat", StringComparison.OrdinalIgnoreCase)
            || signalText.Contains("Guclu Sat", StringComparison.OrdinalIgnoreCase))
        {
            return 4;
        }

        if (signalText.Contains("Al", StringComparison.OrdinalIgnoreCase)
            && !signalText.Contains("Al değil", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (signalText.Contains("Sat", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }

        return 3; // Bekle / İzle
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

        if (r.OpportunityCandidate && r.OpportunityHitRatePercent > 0)
        {
            var g = EstimateExpectedGain(0, r.OpportunityStrong, r.OpportunityHitRatePercent, r.OpportunityConfidence);
            return (g.Text, $"%{r.OpportunityHitRatePercent:N0}");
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

    /// <summary>
    /// FORCE_AL_V37 — boş plan kalmasın; skor + trend ile daha seçici doldur.
    /// </summary>
    private static void EnsureMinimumBuyPlan(
        List<StockAnalysisResult> compliant,
        List<DailyTradePlanItem> target,
        int minPlan,
        bool opportunity = false)
    {
        if (target.Count >= minPlan || compliant.Count == 0)
        {
            return;
        }

        var used = new HashSet<string>(target.Select(b => b.Symbol), StringComparer.OrdinalIgnoreCase);
        var need = minPlan - target.Count;

        var picks = compliant
            .Where(r => !used.Contains(r.Symbol))
            .Where(r =>
            {
                var day = r.SessionDayChangePercent ?? 0m;
                if (day >= 4.0m) return false; // peşinden koşma
                if (day <= -2.0m) return false;
                if (r.Recommendation == SignalRecommendation.StrongSell) return false;
                if (r.SameDayRecommendation is SignalRecommendation.Sell
                    or SignalRecommendation.StrongSell)
                {
                    return false;
                }

                if (r.Score < 52) return false;
                if (r.Rsi is > 0m and (< 38m or > 72m)) return false;
                if (r.Close > 0 && r.Ema50 > 0 && r.Close < r.Ema50 * 0.97m) return false;
                if (r.Macd < r.MacdSignal - 0.05m) return false;
                return true;
            })
            .OrderByDescending(r => r.SameDayHitRatePercent)
            .ThenByDescending(r => r.OpportunityHitRatePercent)
            .ThenByDescending(r => r.Score)
            .ThenByDescending(r => r.ShortHorizonScore)
            .ThenBy(r => r.Symbol)
            .Take(need)
            .ToList();

        foreach (var x in picks)
        {
            var day = x.SessionDayChangePercent ?? 0m;
            var measuredHit = x.SameDayHitRatePercent > 0 ? x.SameDayHitRatePercent
                : x.OpportunityHitRatePercent > 0 ? x.OpportunityHitRatePercent
                : x.NextDayPlus2HitRatePercent;

            var strong = (x.Score >= 68 || x.NextDaySurgeCandidate || x.OpportunityStrong
                    || x.SameDayRecommendation == SignalRecommendation.StrongBuy
                    || x.Recommendation == SignalRecommendation.StrongBuy)
                && day < 3.5m
                && (measuredHit <= 0 || measuredHit >= 58m);

            decimal? hit = measuredHit > 0 ? measuredHit : 62m;
            var conf = strong ? 74 : 60;
            var sellAt = ResolveSellTime(0, conf, hit, strong);
            var item = ToItem(
                x,
                strong ? "Güçlü Al" : "Al",
                strong ? "bg-success" : "bg-primary",
                opportunity ? "Fırsat" : "FORCE_AL_V37",
                strong
                    ? "Güçlü Al · FORCE_AL_V37 (seçici)."
                    : "Al · FORCE_AL_V37 (seçici).",
                hit,
                conf,
                sellAt,
                strong ? "tone-strong" : "tone-al",
                tier: 0,
                strong: strong);
            if (opportunity)
            {
                item.IsOpportunity = true;
            }

            target.Add(item);
            used.Add(x.Symbol);
        }
    }

    private static (string BuyAt, string SellAt, string Note, bool Confirmed) ResolveTodayTiming(
        StockAnalysisResult stock,
        string intradayPlanMode)
    {
        var day = stock.SessionDayChangePercent;
        var strongBuy = stock.SameDayRecommendation == SignalRecommendation.StrongBuy;
        var buy = stock.SameDayRecommendation == SignalRecommendation.Buy;
        var tactical = stock.SameDayLabel.Contains("Teyit", StringComparison.OrdinalIgnoreCase);
        var sell = stock.SameDayRecommendation is SignalRecommendation.Sell or SignalRecommendation.StrongSell;
        var evidence = ValidatedSignalGate.Evaluate(
            stock.SameDayHitRatePercent,
            stock.SameDayHitSampleCount);

        if (sell) return ("Alma", "Şimdi", "Negatif teknik sinyal; yeni pozisyon açma.", true);

        // A +%2/radar candidate is not an entry signal by itself. If the
        // technical engine has produced a real Buy signal, let the confirmed
        // Buy branch below decide the timing; otherwise only show a recheck.
        if (stock.RiskyBuyCandidate && !(strongBuy || buy))
        {
            if (!HasPlus2ClosePotential(stock))
            {
                return ("Alma", "—", "Canlı tahmin aralığı +%2 eşiğine ulaşmıyor; yalnız izle.", false);
            }

            var now = BistMarketHours.GetIstanbulNow().TimeOfDay;
            if (now >= new TimeSpan(16, 0, 0))
            {
                return ("Alma", "—", "Riskli Al için gün sonuna yaklaşıldı; yeni pozisyon açma.", false);
            }

            var planTime = intradayPlanMode.ToLowerInvariant() switch
            {
                "plan10" => new TimeSpan(10, 0, 0),
                "plan11" => new TimeSpan(11, 0, 0),
                "plan12" => new TimeSpan(12, 0, 0),
                "plan13" => new TimeSpan(13, 0, 0),
                "plan15" => new TimeSpan(15, 0, 0),
                _ => new TimeSpan(13, 0, 0)
            };
            var entryPlan = intradayPlanMode is "plan10" or "plan11" or "plan12" or "plan13" or "plan15";
            var planReady = entryPlan && now >= planTime;
            if (intradayPlanMode is "plan17" or "plan18")
            {
                return ("Alma · geç saat", "—", "Yeni giriş için geç saat; yalnız mevcut pozisyonunu izle.", false);
            }

            // Never display a checkpoint that has already passed. Once the
            // selected plan has opened, schedule the next quarter-hour scan.
            var nextQuarter = TimeSpan.FromMinutes((Math.Floor(now.TotalMinutes / 15d) + 1d) * 15d);
            var recheckAt = planReady
                ? (nextQuarter > planTime.Add(TimeSpan.FromMinutes(30))
                    ? nextQuarter
                    : planTime.Add(TimeSpan.FromMinutes(30)))
                : planTime;
            return ($"{recheckAt:hh\\:mm} tekrar kontrol", "—",
                $"Şimdi alma. {recheckAt:hh\\:mm}'te fiyat, hacim ve momentum birlikte Al'a dönerse ekranda 'ŞİMDİ AL' yazacak.", false);
        }

        var chasing = day is > 3m;
        if ((strongBuy || buy) && (evidence.IsVerified || tactical) && !chasing && stock.Score >= 63)
        {
            var now = BistMarketHours.GetIstanbulNow().TimeOfDay;
            if (now >= new TimeSpan(16, 30, 0))
            {
                return ("Alma", "—", "Gün sonuna yaklaşıldı; yeni gün içi pozisyon açma.", false);
            }

            var buyAt = now < new TimeSpan(14, 0, 0) ? "14:00 teyit al" : "Şimdi teyit al";
            var sellAt = strongBuy && evidence.IsStrong ? "17:50 çık" : "17:40 çık";
            return (buyAt, sellAt,
                tactical
                    ? "Teyitli Al: 14:00'te fiyat/hacim olumlu kalmazsa alma."
                    : $"{evidence.Summary} Alış anında fiyat/hacim tekrar teyit edilmeli.", true);
        }

        if (chasing) return ("Alma", "—", $"Günlük hareket +%{day:N1}; peşinden koşma.", false);
        if (stock.Score >= 70 || day is > 1m)
            return ("Tetik bekle", "—", "Fiyat/hacim teyidi gelirse Al sinyaline döner; şu an işlem yok.", false);
        return ("İşlem yok", "—", "Skor veya geçmiş isabet bugün için yeterli değil.", false);
    }

    private static (string Text, string CloseEstimateText, string Note, string Tone) ResolveEodForecast(
        StockAnalysisResult stock,
        bool isDisplayedCloseCandidate)
    {
        var hit = stock.SameDayHitRatePercent;
        var scoreBoost = Math.Clamp((stock.Score - 60m) / 40m, -0.2m, 0.35m);
        var hitBoost = hit > 0 ? Math.Clamp((hit - 55m) / 100m, -0.1m, 0.25m) : 0m;

        if (isDisplayedCloseCandidate)
        {
            var day = stock.SessionDayChangePercent ?? 0m;
            var remainingLow = Math.Max(0.2m, 0.25m + (stock.Score - 50m) / 80m);
            var remainingHigh = Math.Max(0.6m, 0.8m + (stock.ShortHorizonScore - 47m) / 45m);
            var endLow = Math.Round(day + remainingLow, 1);
            var endHigh = Math.Round(day + remainingHigh, 1);
            var candidateMidpoint = Math.Round((remainingLow + remainingHigh) / 2m, 2);
            var candidateEstimate = Math.Round(stock.Close * (1m + candidateMidpoint / 100m), 2);
            return ($"Gün sonu ≈ +%{endLow:N1} – +%{endHigh:N1}", $"₺{candidateEstimate:N2}",
                "Kapanış tahmini teknik senaryodur; +%2 üzeri aralık olasılık veya garanti değildir.", "up");
        }

        (decimal low, decimal high, string tone, string note) range = stock.SameDayRecommendation switch
        {
            SignalRecommendation.StrongBuy =>
                (0.65m + scoreBoost, 1.35m + scoreBoost + hitBoost, "up", "Pozitif teknik teyit · mevcut fiyattan kapanışa yön yukarı."),
            SignalRecommendation.Buy =>
                (0.25m + scoreBoost, 0.75m + scoreBoost + hitBoost, "up", "Pozitif teknik kurulum · kapanışa kadar yukarı olasılığı baskın."),
            SignalRecommendation.StrongSell =>
                (-1.35m - scoreBoost, -0.65m - scoreBoost, "down", "Negatif teknik teyit · mevcut fiyattan kapanışa yön aşağı."),
            SignalRecommendation.Sell =>
                (-0.75m - scoreBoost, -0.25m - scoreBoost, "down", "Negatif teknik kurulum · kapanışa kadar aşağı riski baskın."),
            _ => (0m, 0m, "neutral", "Yön teyidi yok; 18:00 için sayısal tahmin üretme.")
        };

        if (range.tone == "neutral")
        {
            return ("Belirsiz", "—", range.note, range.tone);
        }

        // Ekrandaki "gün sonu" bandı, şu andan sonraki ek hareketi değil
        // önceki kapanışa göre beklenen toplam günlük değişimi göstermelidir.
        var currentDay = stock.SessionDayChangePercent ?? 0m;
        var projectedMoveLow = Math.Round(range.low, 1);
        var projectedMoveHigh = Math.Round(range.high, 1);
        var low = Math.Round(currentDay + projectedMoveLow, 1);
        var high = Math.Round(currentDay + projectedMoveHigh, 1);
        if (range.tone == "down")
        {
            if (low > high) (low, high) = (high, low);
        }
        var text = $"Gün sonu ≈ {(low >= 0 ? "+" : "-")}%{Math.Abs(low):N1} – {(high >= 0 ? "+" : "-")}%{Math.Abs(high):N1}";
        var remainingMidpoint = Math.Round((projectedMoveLow + projectedMoveHigh) / 2m, 2);
        var estimate = Math.Round(stock.Close * (1m + remainingMidpoint / 100m), 2);
        return (text, $"₺{estimate:N2}", range.note, range.tone);
    }

    private static bool HasPlus2ClosePotential(StockAnalysisResult stock)
    {
        var day = stock.SessionDayChangePercent ?? 0m;
        var remainingHigh = Math.Max(
            0.6m,
            0.8m + (stock.ShortHorizonScore - 47m) / 45m);
        return day + remainingHigh >= 2m;
    }

    private static bool IsCloseTargetLabel(string? label) =>
        label?.Contains("Kapanış +%", StringComparison.OrdinalIgnoreCase) == true ||
        label?.Contains("Piyasa öncesi +%", StringComparison.OrdinalIgnoreCase) == true;

    private static bool IsProjectedCloseCandidate(StockAnalysisResult stock)
    {
        var label = stock.RiskyBuyLabel ?? string.Empty;
        var target = label.Contains("+%2", StringComparison.OrdinalIgnoreCase) ? 2m
            : label.Contains("+%1", StringComparison.OrdinalIgnoreCase) ? 1m
            : 0m;
        if (target <= 0m)
        {
            return false;
        }

        var day = stock.SessionDayChangePercent ?? 0m;
        var remainingHigh = Math.Max(
            0.6m,
            0.8m + (stock.ShortHorizonScore - 47m) / 45m);
        return day + remainingHigh >= target;
    }

    /// <summary>
    /// Kurulum üretmezse skor sıralı Al doldur — panoda/yarın planında boş kalmasın.
    /// Peşinden koşma (≥+%4.8) ve Sat sinyalleri hariç.
    /// </summary>
    private static void FillAggressiveBuys(
        List<StockAnalysisResult> compliant,
        List<DailyTradePlanItem> planBuys,
        List<DailyTradePlanItem> opportunityBuys,
        bool intoPlan,
        int take)
    {
        var target = intoPlan ? planBuys : opportunityBuys;
        EnsureMinimumBuyPlan(compliant, target, take, opportunity: !intoPlan);
    }

    private static bool IsAggressiveEligible(StockAnalysisResult r)
    {
        var day = r.SessionDayChangePercent ?? 0m;
        if (day >= 5.5m || day <= -3.5m)
        {
            return false;
        }

        return true;
    }

    private static bool AggressiveIsStrong(StockAnalysisResult r) =>
        r.Score >= 60
        || r.SameDayRecommendation == SignalRecommendation.StrongBuy
        || r.OpportunityStrong
        || r.NextDaySurgeCandidate
        || r.Recommendation == SignalRecommendation.StrongBuy
        || r.ShortHorizonRecommendation == SignalRecommendation.StrongBuy;

    private static decimal AggressiveRank(StockAnalysisResult r)
    {
        var day = r.SessionDayChangePercent ?? 0m;
        var dayBoost = day is >= -0.3m and <= 2.5m ? 8m
            : day is > 2.5m and < 4.8m ? 3m
            : 0m;

        return r.Score
            + r.ShortHorizonScore * 0.35m
            + (r.SameDayHitRatePercent > 0 ? r.SameDayHitRatePercent * 0.2m : 0m)
            + (r.OpportunityHitRatePercent > 0 ? r.OpportunityHitRatePercent * 0.15m : 0m)
            + dayBoost
            + (r.Macd >= r.MacdSignal ? 4m : 0m);
    }

    private static string IndexBadge(SignalRecommendation rec) => rec switch
    {
        SignalRecommendation.StrongBuy => "bg-success",
        SignalRecommendation.Buy => "bg-primary",
        SignalRecommendation.Sell => "bg-warning text-dark",
        SignalRecommendation.StrongSell => "bg-danger",
        _ => "bg-secondary"
    };

    private static string IndexModelText(SignalRecommendation rec) => rec switch
    {
        SignalRecommendation.StrongBuy => "Güçlü Al",
        SignalRecommendation.Buy => "Al",
        SignalRecommendation.Sell => "Sat",
        SignalRecommendation.StrongSell => "Güçlü Sat",
        _ => "Bekle"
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
            RowTone = tone,
            IsOpportunity = false
        };
    }

    private static List<T> TakeDiverseBySector<T>(
        IEnumerable<T> source,
        int limit,
        Func<T, string> sectorSelector)
    {
        var result = new List<T>(limit);
        var leftovers = new List<T>();
        var seenSectors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in source)
        {
            var sector = sectorSelector(item) ?? string.Empty;
            if (seenSectors.Add(sector))
            {
                result.Add(item);
            }
            else
            {
                leftovers.Add(item);
            }

            if (result.Count >= limit)
            {
                return result;
            }
        }

        foreach (var item in leftovers)
        {
            result.Add(item);
            if (result.Count >= limit)
            {
                break;
            }
        }

        return result;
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
