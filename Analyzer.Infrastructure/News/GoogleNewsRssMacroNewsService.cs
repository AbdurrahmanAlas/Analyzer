using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Analyzer.Infrastructure.News;

/// <summary>
/// Google News RSS üzerinden TCMB / Fed / enflasyon / jeopolitik tarar;
/// anahtar kelime ile RiskOn/RiskOff/Caution bias üretir.
/// </summary>
public sealed class GoogleNewsRssMacroNewsService : IMacroNewsImpactService
{
    private const string CacheKey = "macro-news-impact-v1";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(20);

    private static readonly (string Query, string Category)[] Feeds =
    [
        ("TCMB OR PPK OR \"faiz kararı\" OR \"merkez bankası\"", "TCMB"),
        ("Fed OR FOMC OR \"Powell\" faiz", "Fed"),
        ("enflasyon OR TÜFE OR \"enflasyon raporu\" OR CPI", "Enflasyon"),
        ("\"jeopolitik\" OR petrol OR OPEC BIST OR Borsa", "Jeopolitik")
    ];

    private readonly HttpClient _httpClient;
    private readonly IMemoryCache _cache;
    private readonly ILogger<GoogleNewsRssMacroNewsService> _logger;

    public GoogleNewsRssMacroNewsService(
        HttpClient httpClient,
        IMemoryCache cache,
        ILogger<GoogleNewsRssMacroNewsService> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public async Task<MacroNewsImpact> GetImpactAsync(CancellationToken cancellationToken = default)
    {
        if (_cache.TryGetValue(CacheKey, out MacroNewsImpact? cached) && cached is not null)
        {
            cached.FromCache = true;
            return cached;
        }

        try
        {
            // Butonla yükleme — panel açılışını kilitlemez; ~6sn yeter
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(TimeSpan.FromMilliseconds(6000));

            var tasks = Feeds.Select(f => FetchFeedAsync(f.Query, f.Category, budget.Token)).ToArray();
            var batches = await Task.WhenAll(tasks);
            var items = batches.SelectMany(x => x).ToList();

            var impact = MacroNewsImpactClassifier.Build(items);
            impact.FetchedAt = DateTime.Now;
            impact.FromCache = false;
            if (items.Count > 0)
            {
                _cache.Set(CacheKey, impact, CacheTtl);
            }

            return impact;
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Makro haber taraması zaman aşımı — panel bekletilmedi.");
            return Neutral("Haber taraması zaman aşımı · oranlara bias yok.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Makro haber taraması başarısız.");
            return Neutral("Haber taraması yapılamadı (ağ). Oranlara bias uygulanmadı.");
        }
    }

    private static MacroNewsImpact Neutral(string summary) => new()
    {
        Stance = "Neutral",
        StanceLabel = "Nötr",
        StanceBadge = "bg-secondary",
        Summary = summary,
        FetchedAt = DateTime.Now
    };

    private async Task<IReadOnlyList<MacroNewsItem>> FetchFeedAsync(
        string query,
        string category,
        CancellationToken cancellationToken)
    {
        try
        {
            var url =
                "https://news.google.com/rss/search?q="
                + Uri.EscapeDataString(query)
                + "&hl=tr&gl=TR&ceid=TR:tr";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
            request.Headers.TryAddWithoutValidation("Accept", "application/rss+xml, application/xml, text/xml,*/*");

            using var perFeed = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            perFeed.CancelAfter(TimeSpan.FromMilliseconds(1200));

            using var response = await _httpClient.SendAsync(request, perFeed.Token);
            if (!response.IsSuccessStatusCode)
            {
                return Array.Empty<MacroNewsItem>();
            }

            var xml = await response.Content.ReadAsStringAsync(perFeed.Token);
            return ParseRss(xml, category);
        }
        catch
        {
            return Array.Empty<MacroNewsItem>();
        }
    }

    private static IReadOnlyList<MacroNewsItem> ParseRss(string xml, string category)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return Array.Empty<MacroNewsItem>();
        }

        try
        {
            var doc = XDocument.Parse(xml);
            var items = new List<MacroNewsItem>();
            foreach (var item in doc.Descendants("item").Take(8))
            {
                var title = CleanTitle((string?)item.Element("title") ?? string.Empty);
                if (string.IsNullOrWhiteSpace(title))
                {
                    continue;
                }

                var link = (string?)item.Element("link");
                var pubDate = ParseDate((string?)item.Element("pubDate"));
                var source = (string?)item.Element("source") ?? ExtractSource(title) ?? "Google News";
                var scored = MacroNewsImpactClassifier.ScoreHeadline(title, category);

                items.Add(new MacroNewsItem
                {
                    Title = title,
                    Source = source,
                    Category = category,
                    SentimentLabel = scored.Label,
                    ImpactScore = scored.Score,
                    Url = link,
                    PublishedAt = pubDate
                });
            }

            return items;
        }
        catch
        {
            return Array.Empty<MacroNewsItem>();
        }
    }

    private static string CleanTitle(string title)
    {
        title = title.Trim();
        // "Başlık - Kaynak" → başlık
        var idx = title.LastIndexOf(" - ", StringComparison.Ordinal);
        if (idx > 20)
        {
            title = title[..idx].Trim();
        }

        return Regex.Replace(title, @"\s+", " ");
    }

    private static string? ExtractSource(string title)
    {
        var idx = title.LastIndexOf(" - ", StringComparison.Ordinal);
        return idx > 0 ? title[(idx + 3)..].Trim() : null;
    }

    private static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
        {
            return dt.ToLocalTime();
        }

        return null;
    }
}

/// <summary>Başlık anahtar kelime sınıflandırıcısı (LLM yok — kural tabanlı).</summary>
public static class MacroNewsImpactClassifier
{
    public static (decimal Score, string Label) ScoreHeadline(string title, string category)
    {
        var t = Normalize(title);
        decimal score = 0;

        // Olay / uyarı
        if (ContainsAny(t, "yarin", "aciklanacak", "bekleniyor", "gozler", "ppk toplanti", "enflasyon raporu"))
        {
            score -= 1.5m;
        }

        // Risk-off
        if (ContainsAny(t, "faiz artirim", "faiz artışı", "faiz artisi", "sikilasma", "sıkılaşma",
                "hawkish", "savas", "savaş", "jeopolitik gerilim", "petrol yuksel", "petrol yüksel",
                "enflasyon yuksel", "enflasyon yüksel", "beklenti ustu enflasyon", "risk ishtahi bozul"))
        {
            score -= 3m;
        }

        // Risk-on
        if (ContainsAny(t, "faiz indirim", "faiz indirimi", "gevşeme", "gevşeme", "dovish",
                "enflasyon dustu", "enflasyon düştü", "beklenti alti", "beklenti altı",
                "risk ishtahi", "borsa yuksel", "rally"))
        {
            score += 3m;
        }

        // Sabit / nötr karar
        if (ContainsAny(t, "faiz sabit", "degisiklik yapmadi", "değişiklik yapmadı", "hold etti"))
        {
            score += 0.5m;
        }

        // Kategori ağırlığı
        score *= category switch
        {
            "TCMB" => 1.3m,
            "Fed" => 1.1m,
            "Enflasyon" => 1.2m,
            "Jeopolitik" => 1.0m,
            _ => 1.0m
        };

        score = Math.Clamp(score, -5m, 5m);
        var label = score >= 1.5m ? "Olumlu"
            : score <= -1.5m ? "Olumsuz"
            : score < 0 ? "Temkinli"
            : "Nötr";
        return (Math.Round(score, 2), label);
    }

    public static MacroNewsImpact Build(IReadOnlyList<MacroNewsItem> items)
    {
        if (items.Count == 0)
        {
            return new MacroNewsImpact
            {
                Stance = "Neutral",
                StanceLabel = "Nötr",
                StanceBadge = "bg-secondary",
                Summary = "Makro haber bulunamadı · oranlara bias yok."
            };
        }

        // Aynı başlığı tekilleştir
        var unique = items
            .GroupBy(x => x.Title, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(x => Math.Abs(x.ImpactScore)).First())
            .OrderByDescending(x => Math.Abs(x.ImpactScore))
            .ThenByDescending(x => x.PublishedAt ?? DateTime.MinValue)
            .ToList();

        var avg = unique.Average(x => (double)x.ImpactScore);
        var upcoming = unique.Any(x =>
        {
            var n = Normalize(x.Title);
            return ContainsAny(n, "yarin", "aciklanacak", "enflasyon raporu", "ppk");
        });

        // Bias ölçekleri
        var scoreBias = Math.Clamp((decimal)(avg * 2.2), -10m, 10m);
        var hitBias = Math.Clamp((decimal)(avg * 1.8), -8m, 8m);
        var gainBias = Math.Clamp((decimal)(avg * 0.12), -0.5m, 0.5m);

        if (upcoming)
        {
            scoreBias = Math.Min(scoreBias, -2m);
            hitBias = Math.Min(hitBias, -2m);
            gainBias = Math.Min(gainBias, -0.15m);
        }

        string stance;
        string label;
        string badge;
        if (upcoming && Math.Abs(avg) < 2)
        {
            stance = "Caution";
            label = "Temkin · olay var";
            badge = "bg-warning text-dark";
        }
        else if (avg <= -1.2)
        {
            stance = "RiskOff";
            label = "Risk-off";
            badge = "bg-danger";
        }
        else if (avg >= 1.2)
        {
            stance = "RiskOn";
            label = "Risk-on";
            badge = "bg-success";
        }
        else
        {
            stance = "Neutral";
            label = "Nötr";
            badge = "bg-secondary";
        }

        var top = unique.Take(6).ToList();
        var sb = new StringBuilder();
        sb.Append($"Makro tarama · {unique.Count} haber · {label}");
        sb.Append($" · skor {scoreBias:+0.#;-0.#;0} · isabet {hitBias:+0.#;-0.#;0} puan");
        if (upcoming)
        {
            sb.Append(" · yaklaşan olay (TCMB/Fed/enflasyon) → temkin");
        }

        return new MacroNewsImpact
        {
            Stance = stance,
            StanceLabel = label,
            StanceBadge = badge,
            ScoreBias = Math.Round(scoreBias, 1),
            HitRateBias = Math.Round(hitBias, 1),
            ExpectedGainBiasPercent = Math.Round(gainBias, 2),
            Summary = sb.ToString(),
            HasUpcomingEvent = upcoming,
            UpcomingEventNote = upcoming
                ? "Yaklaşan TCMB / Fed / enflasyon açıklaması — volatilite riski yüksek, Al eşiği sıkılaştı."
                : null,
            Headlines = top
        };
    }

    private static string Normalize(string text)
    {
        var t = text.ToLowerInvariant()
            .Replace('ı', 'i')
            .Replace('İ', 'i')
            .Replace('ş', 's')
            .Replace('ğ', 'g')
            .Replace('ü', 'u')
            .Replace('ö', 'o')
            .Replace('ç', 'c');
        return t;
    }

    private static bool ContainsAny(string haystack, params string[] needles)
    {
        foreach (var n in needles)
        {
            if (haystack.Contains(Normalize(n), StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
