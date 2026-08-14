using Analyzer.Domain.Enums;

namespace Analyzer.Application.MarketData;

/// <summary>
/// BIST Katılım Tüm (XKTUM) — 01.05.2026–30.09.2026 dönemi.
/// Takip listesindeki hisseler için resmi endeks üyeliğine göre uygunluk.
/// Kaynak: Borsa İstanbul katılım endeksi duyurusu.
/// </summary>
public static class BistParticipationComplianceCatalog
{
    public const string SourceName = "BIST Katılım Tüm (XKTUM)";
    public static readonly DateOnly PeriodStart = new(2026, 5, 1);
    public static readonly DateOnly PeriodEnd = new(2026, 9, 30);

    /// <summary>Takip evreninde XKTUM bileşeni olanlar.</summary>
    private static readonly HashSet<string> CompliantInTrackedUniverse = new(StringComparer.OrdinalIgnoreCase)
    {
        "ALFAS", "ASELS", "AYEN", "BIMAS", "BUCIM", "CANTE", "CIMSA", "CWENE",
        "EKGYO", "ENJSA", "EREGL", "EUPWR", "GENIL", "GESAN", "GUBRF", "ISDMR",
        "KCAER", "KLSER", "KRDMD", "KTLEV", "LOGO", "MAVI", "PARSN", "PETKM", "PNSUT",
        "QUAGR", "TKFEN", "TUPRS", "YEOTK"
    };

    /// <summary>
    /// Faaliyet alanı gereği asla katılım uygun sayılamaz (faizli finans vb.).
    /// JSON yanlışlıkla Compliant yazsa bile NonCompliant zorlanır.
    /// </summary>
    private static readonly HashSet<string> HardNonCompliant = new(StringComparer.OrdinalIgnoreCase)
    {
        "AKBNK", "GARAN", "ISCTR", "YKBNK", "HALKB", "VAKBN", "SKBNK"
    };

    public static ParticipationComplianceStatus GetStatus(string symbol)
    {
        var normalized = symbol.Trim().ToUpperInvariant();

        if (HardNonCompliant.Contains(normalized))
        {
            return ParticipationComplianceStatus.NonCompliant;
        }

        if (CompliantInTrackedUniverse.Contains(normalized))
        {
            return ParticipationComplianceStatus.Compliant;
        }

        // Takip listesinde olup XKTUM'da yoksa uygun değil (CCOLA, ASTOR, THYAO, holdings...).
        if (BistTrackedStocks.All.Any(x =>
                string.Equals(x.Symbol, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            return ParticipationComplianceStatus.NonCompliant;
        }

        return ParticipationComplianceStatus.Unknown;
    }

    public static string GetDefaultNote(string symbol, ParticipationComplianceStatus status)
    {
        var normalized = symbol.Trim().ToUpperInvariant();
        var period =
            $"{PeriodStart:dd.MM.yyyy}–{PeriodEnd:dd.MM.yyyy}";

        if (HardNonCompliant.Contains(normalized))
        {
            return "Banka / faizli finans; katılım uygun değil.";
        }

        return status switch
        {
            ParticipationComplianceStatus.Compliant =>
                $"BIST Katılım Tüm (XKTUM) bileşeni ({period}).",
            ParticipationComplianceStatus.NonCompliant =>
                normalized switch
                {
                    "CCOLA" => "Coca-Cola İçecek; BIST Katılım Tüm endeksinde yer almıyor — katılım uygun değil.",
                    "ASTOR" => "Astor Enerji; BIST Katılım Tüm endeksinde yer almıyor — katılım uygun değil.",
                    "SASA" => "SASA; BIST Katılım Tüm endeksinde yer almıyor — katılım uygun değil.",
                    "KCHOL" or "SAHOL" or "ALARK" or "DOHOL" =>
                        "Holding; BIST Katılım Tüm endeksinde yer almıyor — katılım uygun değil.",
                    "THYAO" or "PGSUS" or "TAVHL" or "CLEBI" =>
                        "Ulaştırma; BIST Katılım Tüm endeksinde yer almıyor — katılım uygun değil.",
                    _ => $"BIST Katılım Tüm (XKTUM) endeksinde yer almıyor ({period}) — katılım uygun değil."
                },
            _ => "Bu hisse için katılım uygunluk kaydı yok."
        };
    }

    public static bool IsCompliant(string symbol) =>
        GetStatus(symbol) == ParticipationComplianceStatus.Compliant;

    /// <summary>XKTUM katılım evrenindeki takip hissesi sayısı.</summary>
    public static int TrackedCompliantCount => CompliantInTrackedUniverse.Count;

    /// <summary>Katılım paneli tam sayılması için minimum yüklenmiş hisse (API kaçırması toleransı).</summary>
    public static int MinimumLoadedCount => Math.Max(18, (int)Math.Ceiling(TrackedCompliantCount * 0.72));
}
