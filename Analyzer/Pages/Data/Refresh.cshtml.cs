using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Analyzer.Pages.Data;

public class RefreshModel : PageModel
{
    private readonly IMarketDataSyncService _marketDataSyncService;
    private readonly IAnalysisPersistenceService _analysisPersistenceService;
    private readonly ILogger<RefreshModel> _logger;

    public RefreshModel(
        IMarketDataSyncService marketDataSyncService,
        IAnalysisPersistenceService analysisPersistenceService,
        ILogger<RefreshModel> logger)
    {
        _marketDataSyncService = marketDataSyncService;
        _analysisPersistenceService = analysisPersistenceService;
        _logger = logger;
    }

    [BindProperty]
    public int TradingDays { get; set; } = 260;

    [BindProperty]
    public bool PersistSignals { get; set; } = true;

    public MarketDataSyncResult? Result { get; private set; }

    public AnalysisPersistenceResult? PersistenceResult { get; private set; }

    public string? PersistenceError { get; private set; }

    public async Task OnPostAsync()
    {
        TradingDays = Math.Clamp(TradingDays, 60, 1300);
        Result = await _marketDataSyncService.SyncAsync(
            TradingDays,
            HttpContext.RequestAborted);

        if (!PersistSignals)
        {
            return;
        }

        try
        {
            PersistenceResult = await _analysisPersistenceService.PersistLatestAsync(
                HttpContext.RequestAborted);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Sinyal kaydı başarısız.");
            PersistenceError = $"Fiyatlar kaydedildi ancak sinyal kaydı başarısız: {exception.Message}";
        }
    }
}
