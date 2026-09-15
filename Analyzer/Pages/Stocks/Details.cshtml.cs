using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Enums;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Analyzer.Pages.Stocks;

public class DetailsModel : PageModel
{
    private readonly IStockDetailService _stockDetailService;

    public DetailsModel(IStockDetailService stockDetailService)
    {
        _stockDetailService = stockDetailService;
    }

    public StockDetailDashboard Stock { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(string symbol)
    {
        var stock = await _stockDetailService.GetAsync(symbol, HttpContext.RequestAborted);

        if (stock is null)
        {
            ViewData["DetailLoadWarning"] = $"{symbol} için geçmiş grafik verisi bulunamadı.";
            Stock = new StockDetailDashboard { Symbol = symbol?.ToUpperInvariant() ?? "-" };
            return Page();
        }

        Stock = stock;
        return Page();
    }

    public static string GetReturnClass(decimal returnPercent)
    {
        return returnPercent >= 0 ? "text-success" : "text-danger";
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
}
