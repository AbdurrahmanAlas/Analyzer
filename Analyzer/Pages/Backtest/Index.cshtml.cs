using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Enums;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Analyzer.Pages.Backtest;

public class IndexModel : PageModel
{
    private readonly IBacktestService _backtestService;

    public IndexModel(IBacktestService backtestService)
    {
        _backtestService = backtestService;
    }

    public BacktestDashboard Dashboard { get; private set; } = new();

    [BindProperty(SupportsGet = true)]
    public int HorizonTradingDays { get; set; } = 10;

    [BindProperty(SupportsGet = true)]
    public int MinimumScore { get; set; } = 85;

    [BindProperty(SupportsGet = true)]
    public bool OnlyParticipationCompliant { get; set; }

    public async Task OnGetAsync()
    {
        HorizonTradingDays = Math.Clamp(HorizonTradingDays, 3, 30);
        MinimumScore = Math.Clamp(MinimumScore, 65, 95);
        Dashboard = await _backtestService.RunAsync(
            HorizonTradingDays,
            MinimumScore,
            OnlyParticipationCompliant,
            HttpContext.RequestAborted);
    }

    public static string GetRecommendationText(SignalRecommendation recommendation)
    {
        return recommendation switch
        {
            SignalRecommendation.StrongBuy => "Güçlü Al",
            SignalRecommendation.Buy => "Al",
            SignalRecommendation.Hold => "Bekle",
            SignalRecommendation.Sell => "Sat",
            SignalRecommendation.StrongSell => "Güçlü Sat",
            _ => "Bekle"
        };
    }

    public static string GetReturnClass(decimal returnPercent)
    {
        return returnPercent >= 0 ? "text-success" : "text-danger";
    }
}
