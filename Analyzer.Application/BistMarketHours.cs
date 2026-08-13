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
        if (tradingDays == 0)
        {
            return d;
        }

        var step = tradingDays > 0 ? 1 : -1;
        var left = Math.Abs(tradingDays);
        while (left > 0)
        {
            d = d.AddDays(step);
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                left--;
            }
        }

        return d;
    }

    /// <summary>
    /// Kontrol dropdown: geçmiş 3 + bugün (seans günü) + gelecek 2 işlem günü.
    /// </summary>
    public static IReadOnlyList<ControlDateOption> GetControlDateOptions(DateTime? istanbulTime = null)
    {
        var now = istanbulTime ?? GetIstanbulNow();
        var session = GetSessionDate(now);
        // Hafta sonu: son Cuma’yı “bugün” referansı yap
        while (session.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            session = session.AddDays(-1);
        }

        var list = new List<ControlDateOption>();
        for (var i = 3; i >= 1; i--)
        {
            var d = AddTradingDays(session, -i);
            list.Add(new ControlDateOption(d, "past", $"{d:dd.MM.yyyy} · geçmiş"));
        }

        list.Add(new ControlDateOption(session, "today", $"{session:dd.MM.yyyy} · bugün"));
        list.Add(new ControlDateOption(AddTradingDays(session, 1), "forward", $"{AddTradingDays(session, 1):dd.MM.yyyy} · yarın"));
        list.Add(new ControlDateOption(AddTradingDays(session, 2), "forward", $"{AddTradingDays(session, 2):dd.MM.yyyy} · +2 gün"));
        return list;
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

public sealed record ControlDateOption(DateTime Date, string Kind, string Label);
