using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;

namespace Analyzer.Services;

/// <summary>
/// Uygulama acilir acilmaz paneli arka planda yukler; ilk sayfa acilisi hizlanir.
/// Host iptal token'i ile baglanmaz; uygulama kapanirken arka plan task'i crash etmez.
/// </summary>
public sealed class DashboardWarmupHostedService : IHostedService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<DashboardWarmupHostedService> _logger;
    private CancellationTokenSource? _warmupCts;

    public DashboardWarmupHostedService(
        IServiceProvider serviceProvider,
        ILogger<DashboardWarmupHostedService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _warmupCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        _ = Task.Run(async () =>
        {
            try
            {
                // Uygulama ayaga kalkinca hemen onbellek doldur; ilk API cevabi cache'ten gelsin.
                await Task.Delay(200, _warmupCts.Token);

                using var scope = _serviceProvider.CreateScope();
                var liveService = scope.ServiceProvider.GetRequiredService<IDashboardLiveService>();
                await liveService.GetDashboardAsync(_warmupCts.Token);
                _logger.LogInformation("Dashboard onyukleme tamamlandi.");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Dashboard onyukleme basarisiz oldu.");
            }
        });

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            _warmupCts?.Cancel();
            _warmupCts?.Dispose();
        }
        catch
        {
        }

        return Task.CompletedTask;
    }
}
