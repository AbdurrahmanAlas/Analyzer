using Analyzer.Application;
using Analyzer.Application.Models;
using Analyzer.Application.Services;
using Analyzer.Domain.Enums;
using Analyzer.Pages;

namespace Analyzer.Services;

public static class InstantBuyMapper
{
    public static InstantBuyResponse Map(
        StockAnalysisDashboard dashboard,
        bool fromCache,
        bool isPending,
        bool isSessionOpen,
        string controlKind)
    {
        var analyzedAt = dashboard.AnalyzedAt == default ? DateTime.Now : dashboard.AnalyzedAt;
        var useToday = controlKind == "today" && isSessionOpen;

        List<InstantBuyItem> items;
        if (useToday)
        {
            var planTimes = DailyTradePlanBuilder.Build(dashboard.Results, isSessionOpen).Buys
                .ToDictionary(x => x.Symbol, StringComparer.OrdinalIgnoreCase);
            var strictItems = dashboard.Results
                .Where(x => x.ParticipationCompliance.IsCompliant && IsInstantTableRow(x, isSessionOpen))
                .OrderBy(x => InstantRowRank(x))
                .ThenByDescending(x => x.Score)
                .ThenByDescending(x => x.SessionDayChangePercent ?? -999m)
                .Select(x =>
                {
                    var item = MapItem(x);
                    if (item.SignalKey is nameof(SignalRecommendation.Buy) or nameof(SignalRecommendation.StrongBuy))
                    {
                        item.BuyAt = "Şimdi";
                        item.SellAt = planTimes.TryGetValue(item.Symbol, out var plan)
                            ? plan.SellAt
                            : "16:00";
                    }

                    return item;
                })
                .ToList();

            // Al adayı olmasa bile canlı hareketi saklama: kullanıcı hangi
            // hisselerin gerçekten hareket ettiğini görsün. Bu satırlar Al
            // değildir; teknik teyit oluşana kadar "Bekle/İzle" kalır.
            var used = new HashSet<string>(strictItems.Select(x => x.Symbol), StringComparer.OrdinalIgnoreCase);
            var movers = dashboard.Results
                .Where(x => x.ParticipationCompliance.IsCompliant && !used.Contains(x.Symbol))
                .OrderByDescending(x => Math.Abs(x.SessionDayChangePercent ?? 0m))
                .ThenByDescending(x => x.VolumeChangePercent)
                .Take(12)
                .Select(MapItem)
                .ToList();

            items = strictItems
                .Concat(movers)
                .Take(12)
                .ToList();
        }
        else
        {
            var plan = DailyTradePlanBuilder.Build(dashboard.Results, isSessionOpen);
            items = plan.Buys
                .Take(8)
                .Select(x =>
                {
                    var item = new InstantBuyItem
                    {
                        Symbol = x.Symbol,
                        Name = x.Name,
                        Signal = x.SignalText,
                        SignalKey = x.SignalText.Contains("Güçlü", StringComparison.OrdinalIgnoreCase)
                            ? nameof(SignalRecommendation.StrongBuy)
                            : nameof(SignalRecommendation.Buy),
                        SignalBadge = x.SignalBadge,
                        Close = x.Close,
                        Score = null,
                        Summary = x.Summary,
                        BuyAt = x.BuyAt,
                        SellAt = x.SellAt
                    };
                    FillAction(item);
                    return item;
                })
                .ToList();
        }

        var strongCount = items.Count(x => x.SignalKey == nameof(SignalRecommendation.StrongBuy));
        var buyCount = items.Count(x =>
            x.SignalKey is nameof(SignalRecommendation.Buy) or nameof(SignalRecommendation.StrongBuy));
        var chainSellCount = items.Count(x => x.ProfitChainSuggestSell);

        string verdict;
        string headline;
        string detail;

        if (chainSellCount > 0 && buyCount == 0)
        {
            verdict = "Sat";
            headline = chainSellCount == 1
                ? $"SAT — {items[0].Symbol}"
                : $"SAT — {chainSellCount} hisse";
            detail = "Satırdaki sat sınırı: o %'den sonra genelde düşer.";
        }
        else if (strongCount > 0)
        {
            verdict = "Güçlü Al";
            var firstBuy = items.FirstOrDefault(x =>
                x.SignalKey is nameof(SignalRecommendation.StrongBuy) or nameof(SignalRecommendation.Buy));
            headline = buyCount == 1 && firstBuy is not null
                ? $"GÜÇLÜ AL — {firstBuy.Symbol}"
                : $"GÜÇLÜ AL — {strongCount} hisse";
            detail = chainSellCount > 0
                ? $"{chainSellCount} hisse sat eşiğinde. Sat sınırına bak."
                : "Tablodaki Al satırları. Sat sınırına gelince çık.";
        }
        else if (buyCount > 0)
        {
            verdict = "Al";
            headline = buyCount == 1
                ? $"AL — {items[0].Symbol}"
                : $"AL — {buyCount} hisse";
            detail = "Tablodaki Al satırları. Sat sınırına gelince çık.";
        }
        else
        {
            verdict = "Bekle";
            headline = useToday
                ? "BEKLE — bugün katılım Al yok"
                : "BEKLE — yarın katılım Al planı yok";
            detail = useToday
                ? "Seans açık; katılım Al gelince tabloda görünür."
                : "Yarın planı oluşunca tabloda listelenir.";
        }

        return new InstantBuyResponse
        {
            AnalyzedAt = analyzedAt,
            FromCache = fromCache,
            IsPending = isPending,
            IsSessionOpen = isSessionOpen,
            Verdict = verdict,
            VerdictHeadline = headline,
            VerdictDetail = detail,
            Items = items
        };
    }

    private static bool IsInstantTableRow(StockAnalysisResult x, bool isSessionOpen)
    {
        // Dünkü kapanış SAT'ı bugünün anlık tablosuna girmez.
        if (isSessionOpen && !x.IsTodayBar && x.ProfitChainSuggestSell
            && x.SameDayRecommendation is not SignalRecommendation.Buy
            and not SignalRecommendation.StrongBuy)
        {
            return false;
        }

        if (x.SameDayRecommendation is SignalRecommendation.Buy or SignalRecommendation.StrongBuy)
        {
            return true;
        }

        if (!x.ProfitChainSuggestSell || (isSessionOpen && !x.IsTodayBar))
        {
            return false;
        }

        var summary = x.SameDaySummary ?? string.Empty;
        return summary.Contains("Yeşil gün", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("fırsat", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("Günlük Al", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("Günlük Güçlü", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("Güçlü Al", StringComparison.OrdinalIgnoreCase)
            || summary.Contains("Güçlü kapanış", StringComparison.OrdinalIgnoreCase);
    }

    private static int InstantRowRank(StockAnalysisResult x)
    {
        if (x.ProfitChainSuggestSell) return 0;
        if (x.SameDayRecommendation == SignalRecommendation.StrongBuy) return 1;
        if (x.SameDayRecommendation == SignalRecommendation.Buy) return 2;
        return 3;
    }

    private static InstantBuyItem MapItem(StockAnalysisResult x)
    {
        var item = new InstantBuyItem
        {
            Symbol = x.Symbol,
            Name = x.Name,
            Signal = x.SameDayLabel,
            SignalKey = x.SameDayRecommendation.ToString(),
            SignalBadge = IndexModel.GetRecommendationBadge(x.SameDayRecommendation),
            Close = x.Close,
            SessionDayChangePercent = x.SessionDayChangePercent,
            Score = x.Score,
            Summary = x.SameDaySummary,
            IsTodayBar = x.IsTodayBar,
            ProfitChainZone = x.ProfitChainZone,
            ProfitChainLabel = x.ProfitChainLabel,
            ProfitChainSummary = x.ProfitChainSummary,
            ProfitChainSuggestSell = x.ProfitChainSuggestSell,
            ProfitChainTypicalPeakPercent = x.ProfitChainTypicalPeakPercent,
            ProfitChainRemainingToPeakPercent = Math.Max(0, x.ProfitChainTypicalPeakPercent
                - (x.SessionDayChangePercent ?? 0m))
        };
        FillAction(item);
        return item;
    }

    private static void FillAction(InstantBuyItem item)
    {
        var peak = item.ProfitChainTypicalPeakPercent;
        var remaining = item.ProfitChainRemainingToPeakPercent;
        var zone = item.ProfitChainZone ?? string.Empty;

        if (!item.IsTodayBar)
        {
            if (item.SignalKey is nameof(SignalRecommendation.Buy) or nameof(SignalRecommendation.StrongBuy))
            {
                item.ActionText = "AL";
                item.PeakHint = peak > 0
                    ? $"+%{peak:N1}'e kadar yer var — sonra sat"
                    : "Sat saatinde çık";
            }
            else
            {
                item.ActionText = item.Signal;
                item.PeakHint = peak > 0 ? $"+%{peak:N1} sat sınırı" : "—";
            }
            return;
        }

        if ((item.ProfitChainSuggestSell || zone is "break" or "fade") && item.IsTodayBar)
        {
            item.ActionText = "SAT ŞİMDİ";
            item.PeakHint = peak > 0
                ? $"+%{peak:N1} sonrası düşer — daha yükselmez"
                : "Zirve bölgesi — sat";
            return;
        }

        if (zone == "near")
        {
            item.ActionText = "SAT YAKIN";
            item.PeakHint = peak > 0
                ? $"Zirve +%{peak:N1} · az kaldı, orada sat"
                : "Zirveye yaklaştı";
            return;
        }

        if (item.SignalKey is nameof(SignalRecommendation.Buy) or nameof(SignalRecommendation.StrongBuy))
        {
            item.ActionText = item.SignalKey == nameof(SignalRecommendation.StrongBuy) ? "AL" : "AL";
            item.PeakHint = peak > 0 && remaining > 0
                ? $"+%{peak:N1}'e kadar yer var — sonra sat"
                : (peak > 0 ? $"+%{peak:N1} sat sınırı" : "Sat saatinde çık");
            return;
        }

        item.ActionText = item.Signal;
        item.PeakHint = "—";
    }
}
