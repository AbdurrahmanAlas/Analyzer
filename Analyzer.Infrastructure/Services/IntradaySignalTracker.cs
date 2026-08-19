using Analyzer.Application;
using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Entities;
using Analyzer.Domain.Enums;
using Analyzer.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Analyzer.Infrastructure.Services;

public sealed class IntradaySignalTracker : IIntradaySignalTracker
{
    private readonly AnalyzerDbContext _context;
    private readonly ILogger<IntradaySignalTracker> _logger;

    public IntradaySignalTracker(
        AnalyzerDbContext context,
        ILogger<IntradaySignalTracker> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task TrackAsync(
        IReadOnlyList<StockAnalysisResult> results,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!BistMarketHours.IsSessionOpen() || results.Count == 0)
            {
                return;
            }

            var sessionDate = BistMarketHours.GetSessionDate();
            var now = BistMarketHours.GetIstanbulNow();

            var existingStates = await _context.IntradaySignalStates
                .Where(x => x.SessionDate == sessionDate)
                .ToDictionaryAsync(x => x.Symbol, cancellationToken);

            foreach (var result in results)
            {
                // Ekrandaki "Anlık karar" ile aynı motoru kaydet. Genel teknik
                // Recommendation, gün içi işlem kararı değildir ve aynı fiyatta
                // gereksiz Al/Tut/Sat zikzakları üretebiliyordu.
                var recommendation = result.RiskyBuyCandidate &&
                    result.RiskyBuyLabel.Contains("+%2", StringComparison.Ordinal)
                    ? "ClosePlus2Candidate"
                    : result.SameDayRecommendation.ToString();

                if (!existingStates.TryGetValue(result.Symbol, out var state))
                {
                    _context.IntradaySignalStates.Add(new IntradaySignalState
                    {
                        Symbol = result.Symbol,
                        SessionDate = sessionDate,
                        Recommendation = recommendation,
                        Score = result.Score,
                        ClosePrice = result.Close,
                        UpdatedAt = now
                    });

                    continue;
                }

                var priceMovePercent = state.ClosePrice > 0
                    ? Math.Abs((result.Close - state.ClosePrice) / state.ClosePrice * 100m)
                    : 0m;
                var elapsed = now - state.UpdatedAt;
                var meaningfulPriceMove = priceMovePercent >= 0.25m;
                var enoughTimePassed = elapsed >= TimeSpan.FromMinutes(2);

                // Sinyal ancak fiyat da anlamlı biçimde değişmişse kayda geçer.
                // Böylece AYEN örneğindeki aynı fiyatta art arda Tut/Sat satırları
                // "canlı sinyal" gibi görünmez.
                if (state.Recommendation != recommendation &&
                    meaningfulPriceMove && enoughTimePassed)
                {
                    _context.IntradaySignalChanges.Add(new IntradaySignalChange
                    {
                        Symbol = result.Symbol,
                        SessionDate = sessionDate,
                        ChangedAt = now,
                        PreviousRecommendation = state.Recommendation,
                        NewRecommendation = recommendation,
                        PreviousScore = state.Score,
                        NewScore = result.Score,
                        ClosePrice = result.Close
                    });

                    state.Recommendation = recommendation;
                }

                state.Score = result.Score;
                state.ClosePrice = result.Close;
                state.UpdatedAt = now;
            }

            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Intraday sinyal kaydi basarisiz.");
        }
    }

    public async Task<IReadOnlyList<IntradaySignalChangeDto>> GetTodayChangesAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var sessionDate = BistMarketHours.GetSessionDate();

            var changes = await _context.IntradaySignalChanges
                .Where(x => x.SessionDate == sessionDate)
                .OrderByDescending(x => x.ChangedAt)
                .ToListAsync(cancellationToken);

            // Karar ekranında her hisse için yalnız son teyitli değişimi göster.
            // Ayrıntılı ham geçmiş, aynı gün içinde çok sık değişebileceği için
            // yatırım kararı ekranında yararlı değildir.
            changes = changes
                .GroupBy(x => x.Symbol, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .OrderByDescending(x => x.ChangedAt)
                .Take(30)
                .ToList();

            var symbols = changes.Select(x => x.Symbol).Distinct().ToList();
            var names = await _context.Stocks
                .Where(x => symbols.Contains(x.Symbol))
                .ToDictionaryAsync(x => x.Symbol, x => x.Name, cancellationToken);

            return changes
                .Select(change => new IntradaySignalChangeDto
                {
                    Symbol = change.Symbol,
                    Name = names.GetValueOrDefault(change.Symbol, change.Symbol),
                    ChangedAt = change.ChangedAt,
                    PreviousRecommendation = change.PreviousRecommendation,
                    NewRecommendation = change.NewRecommendation,
                    PreviousRecommendationText = GetRecommendationText(change.PreviousRecommendation),
                    NewRecommendationText = GetRecommendationText(change.NewRecommendation),
                    PreviousScore = change.PreviousScore,
                    NewScore = change.NewScore,
                    ClosePrice = change.ClosePrice
                })
                .ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Intraday sinyal listesi okunamadi.");
            return Array.Empty<IntradaySignalChangeDto>();
        }
    }

    private static string GetRecommendationText(string recommendation)
    {
        if (string.Equals(recommendation, "ClosePlus2Candidate", StringComparison.OrdinalIgnoreCase))
        {
            return "Kapanış +%2 adayı";
        }

        if (!Enum.TryParse<SignalRecommendation>(recommendation, true, out var parsed))
        {
            return recommendation;
        }

        return parsed switch
        {
            SignalRecommendation.StrongBuy => "Güçlü Al",
            SignalRecommendation.Buy => "Al",
            SignalRecommendation.Hold => "Tut",
            SignalRecommendation.Sell => "Sat",
            SignalRecommendation.StrongSell => "Güçlü Sat",
            _ => recommendation
        };
    }
}
