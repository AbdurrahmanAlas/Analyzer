using Analyzer.Application.Interfaces;
using Analyzer.Domain.Entities;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Analyzer.Pages.Signals;

public class HistoryModel : PageModel
{
    private readonly IStockRepository _stockRepository;

    public HistoryModel(IStockRepository stockRepository)
    {
        _stockRepository = stockRepository;
    }

    public IReadOnlyList<Signal> Signals { get; private set; } = Array.Empty<Signal>();

    public async Task OnGetAsync()
    {
        Signals = await _stockRepository.GetRecentSignalsAsync(200);
    }

    public static string GetSignalText(string signalType)
    {
        return signalType switch
        {
            "StrongBuy" => "Güçlü Al",
            "Buy" => "Al",
            "Hold" => "Bekle",
            "Sell" => "Sat",
            "StrongSell" => "Güçlü Sat",
            _ => signalType
        };
    }

    public static string GetSignalBadge(string signalType)
    {
        return signalType switch
        {
            "StrongBuy" => "bg-success",
            "Buy" => "bg-primary",
            "Hold" => "bg-secondary",
            "Sell" => "bg-warning text-dark",
            "StrongSell" => "bg-danger",
            _ => "bg-secondary"
        };
    }
}
