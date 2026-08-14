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
            items = dashboard.Results
                .Where(x => x.ParticipationCompliance.IsCompliant &&
                            x.SameDayRecommendation is SignalRecommendation.Buy
                                or SignalRecommendation.StrongBuy)
                .OrderBy(x => TechnicalScoreEngine.GetRecommendationSortRank(x.SameDayRecommendation))
                .ThenByDescending(x => x.Score)
                .ThenByDescending(x => x.SessionDayChangePercent ?? -999m)
                .Select(x => new InstantBuyItem
                {
                    Symbol = x.Symbol,
                    Name = x.Name,
                    Signal = x.SameDayLabel,
                    SignalKey = x.SameDayRecommendation.ToString(),
                    SignalBadge = IndexModel.GetRecommendationBadge(x.SameDayRecommendation),
                    Close = x.Close,
                    SessionDayChangePercent = x.SessionDayChangePercent,
                    Score = x.Score,
                    Summary = x.SameDaySummary
                })
                .ToList();
        }
        else
        {
            var plan = DailyTradePlanBuilder.Build(dashboard.Results, isSessionOpen);
            items = plan.Buys
                .Select(x => new InstantBuyItem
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
                })
                .ToList();
        }

        var strongCount = items.Count(x => x.SignalKey == nameof(SignalRecommendation.StrongBuy));
        var buyCount = items.Count;

        string verdict;
        string headline;
        string detail;

        if (strongCount > 0)
        {
            verdict = "Güçlü Al";
            headline = buyCount == 1
                ? $"GÜÇLÜ AL — {items[0].Symbol}"
                : $"GÜÇLÜ AL — {strongCount} hisse";
            detail = string.Join(" · ", items.Select(x => $"{x.Symbol} ({x.Signal})"));
        }
        else if (buyCount > 0)
        {
            verdict = "Al";
            headline = buyCount == 1
                ? $"AL — {items[0].Symbol}"
                : $"AL — {buyCount} hisse";
            detail = string.Join(" · ", items.Select(x => $"{x.Symbol} ({x.Signal})"));
        }
        else
        {
            verdict = "Bekle";
            headline = useToday
                ? "BEKLE — bugün katılım Al yok"
                : "BEKLE — yarın katılım Al planı yok";
            detail = useToday
                ? "Seans açık; katılım uygun Güçlü Al / Al sinyali gelince burada görünür."
                : "Yarın planı oluşunca burada listelenir.";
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
}
