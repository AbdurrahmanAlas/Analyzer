using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Enums;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Analyzer.Pages.Participation;

public class IndexModel : PageModel
{
    private readonly IMarketDataProvider _marketDataProvider;
    private readonly IParticipationComplianceProvider _participationComplianceProvider;

    public IndexModel(
        IMarketDataProvider marketDataProvider,
        IParticipationComplianceProvider participationComplianceProvider)
    {
        _marketDataProvider = marketDataProvider;
        _participationComplianceProvider = participationComplianceProvider;
    }

    public IReadOnlyList<ParticipationStockRow> Stocks { get; private set; } =
        Array.Empty<ParticipationStockRow>();

    public int MissingPurificationRateCount { get; private set; }

    public async Task OnGetAsync()
    {
        var trackedStocks = await _marketDataProvider.GetTrackedStocksAsync(HttpContext.RequestAborted);

        Stocks = trackedStocks
            .Select(stock => new ParticipationStockRow(
                stock.Symbol,
                stock.Name,
                stock.Sector,
                _participationComplianceProvider.GetBySymbol(stock.Symbol)))
            .OrderByDescending(x => x.Profile.IsCompliant)
            .ThenBy(x => x.Profile.Status)
            .ThenBy(x => x.Symbol)
            .ToList();
        MissingPurificationRateCount = Stocks.Count(x =>
            x.Profile.IsCompliant && !x.Profile.PurificationRatePercent.HasValue);
    }

    public static string GetComplianceText(ParticipationComplianceStatus status)
    {
        return status switch
        {
            ParticipationComplianceStatus.Compliant => "Katılım Uygun",
            ParticipationComplianceStatus.NonCompliant => "Uygun Değil",
            _ => "Teyit Yok"
        };
    }

    public static string GetComplianceBadge(ParticipationComplianceStatus status)
    {
        return status switch
        {
            ParticipationComplianceStatus.Compliant => "bg-success",
            ParticipationComplianceStatus.NonCompliant => "bg-danger",
            _ => "bg-secondary"
        };
    }

    public static string GetPurificationRateText(decimal? purificationRatePercent)
    {
        return purificationRatePercent.HasValue
            ? $"{purificationRatePercent.Value:N2}%"
            : "Oran girilmedi";
    }

    public sealed record ParticipationStockRow(
        string Symbol,
        string Name,
        string Sector,
        ParticipationComplianceProfile Profile);
}
