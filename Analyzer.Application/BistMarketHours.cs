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
