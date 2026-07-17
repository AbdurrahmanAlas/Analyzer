namespace Analyzer.Application;

public static class BistMarketHours
{
    private static readonly TimeZoneInfo IstanbulTimeZone = ResolveIstanbulTimeZone();

    public static DateTime GetIstanbulNow()
    {
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, IstanbulTimeZone);
    }

    public static bool IsSessionOpen(DateTime? istanbulTime = null)
    {
        var now = istanbulTime ?? GetIstanbulNow();

        if (now.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return false;
        }

        var time = now.TimeOfDay;
        return time >= TimeSpan.FromHours(10) && time < TimeSpan.FromHours(18);
    }

    public static DateTime GetSessionDate(DateTime? istanbulTime = null)
    {
        return (istanbulTime ?? GetIstanbulNow()).Date;
    }

    /// <summary>
    /// Seans açıksa bugün; seans kapalıysa bir sonraki işlem günü (hafta sonunu atlar).
    /// Ertesi gün +%5 tablosu hedef tarihi için.
    /// </summary>
    public static DateTime GetNextTradingSessionDate(DateTime? istanbulTime = null)
    {
        var now = istanbulTime ?? GetIstanbulNow();
        if (IsSessionOpen(now))
        {
            // Seans içinde: bugünkü kapanışa göre tahmin yarın içindir
            return AddTradingDays(now.Date, 1);
        }

        // Seans öncesi (sabah): son kapanış → bugünü hedefler
        // Seans sonrası / hafta sonu: sonraki işlem günü
        if (now.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
            && now.TimeOfDay < TimeSpan.FromHours(10))
        {
            return now.Date;
        }

        return AddTradingDays(now.Date, 1);
    }

    public static DateTime AddTradingDays(DateTime date, int tradingDays)
    {
        var d = date.Date;
        var left = tradingDays;
        while (left > 0)
        {
            d = d.AddDays(1);
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                left--;
            }
        }

        return d;
    }

    private static TimeZoneInfo ResolveIstanbulTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Turkey Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        }
    }
}
