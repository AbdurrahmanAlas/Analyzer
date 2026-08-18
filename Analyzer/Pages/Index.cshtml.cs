using Analyzer.Application;
using Analyzer.Application.Interfaces;
using Analyzer.Application.Models;
using Analyzer.Domain.Enums;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Analyzer.Pages
{
    public class IndexModel : PageModel
    {
        private readonly IConfiguration _configuration;

        public IndexModel(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        public StockAnalysisDashboard Dashboard { get; private set; } = new()
        {
            AnalysisDate = DateTime.Today,
            AnalyzedAt = DateTime.Now
        };

        public bool LiveRefreshEnabled { get; private set; } = true;

        public int LiveRefreshIntervalSeconds { get; private set; } = 120;

        public bool IsSessionOpen { get; private set; }

        public bool DeferDataLoad { get; private set; } = true;

        public IReadOnlyList<IntradaySignalChangeDto> TodaySignalChanges { get; private set; } =
            Array.Empty<IntradaySignalChangeDto>();

        [BindProperty(SupportsGet = true)]
        public bool OnlyParticipationCompliant { get; set; }

        [BindProperty(SupportsGet = true)]
        // "Riskli Al" ayrı bir görünüm modudur; gerçek karar enumu değildir.
        // Böylece normal Al eşiği gevşetilmeden isteğe bağlı gösterilir.
        public string? RecommendationFilter { get; set; }

        public IReadOnlyList<StockAnalysisResult> FilteredResults { get; private set; } =
            Array.Empty<StockAnalysisResult>();

        public IReadOnlyList<StockAnalysisResult> FilteredTopOpportunities { get; private set; } =
            Array.Empty<StockAnalysisResult>();

        public void OnGet()
        {
            // Sayfa aninda acilsin; veri /api/dashboard/live uzerinden JS ile gelir.
            LiveRefreshEnabled = _configuration.GetValue("LiveRefresh:Enabled", true);
            LiveRefreshIntervalSeconds = Math.Clamp(
                _configuration.GetValue("LiveRefresh:IntervalSeconds", 45),
                30,
                600);
            IsSessionOpen = BistMarketHours.IsSessionOpen();
            DeferDataLoad = true;
            Dashboard = new StockAnalysisDashboard
            {
                AnalysisDate = DateTime.Today,
                AnalyzedAt = DateTime.Now
            };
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

        public static string GetRecommendationBadge(SignalRecommendation recommendation)
        {
            return recommendation switch
            {
                SignalRecommendation.StrongBuy => "bg-success",
                SignalRecommendation.Buy => "bg-primary",
                SignalRecommendation.Hold => "bg-secondary",
                SignalRecommendation.Sell => "bg-warning text-dark",
                SignalRecommendation.StrongSell => "bg-danger",
                _ => "bg-secondary"
            };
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
}
