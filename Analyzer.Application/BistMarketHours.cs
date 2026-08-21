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

    /// <summary>
    /// Ekranda "son kesin kapanış" diye gösterilebilecek en yeni işlem günü.
    /// Seans öncesinde bugünün değil, bir önceki işlem gününün kapanışı kullanılır.
    /// </summary>
    public static DateTime GetLatestCompletedTradingSessionDate(DateTime? istanbulTime = null)
    {
        var now = istanbulTime ?? GetIstanbulNow();
        var date = now.Date;

        while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            date = date.AddDays(-1);
        }

        return now.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) &&
               now.TimeOfDay < TimeSpan.FromHours(10)
            ? AddTradingDays(date, -1)
            : date;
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
    /// Kontrol dropdown: sade görünüm — dün, bugün ve yarın.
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
        var yesterday = AddTradingDays(session, -1);
        list.Add(new ControlDateOption(yesterday, "past", $"{yesterday:dd.MM.yyyy} · dün"));
        list.Add(new ControlDateOption(session, "today", $"{session:dd.MM.yyyy} · bugün"));
        var tomorrow = AddTradingDays(session, 1);
        list.Add(new ControlDateOption(tomorrow, "forward", $"{tomorrow:dd.MM.yyyy} · yarın"));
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
