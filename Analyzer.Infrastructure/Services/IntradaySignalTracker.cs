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
                var recommendation = result.Recommendation.ToString();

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

                if (state.Recommendation != recommendation)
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
