using System.ComponentModel;
using System.Globalization;

namespace AgentOrchestrator.Tools;

/// <summary>
/// Date and time related tools available to the DateTimeAgent.
/// </summary>
[AgentToolClass("DateTime")]
public static class DateTimeTools
{
    [Description("Returns the current date and time in ISO 8601 format (yyyy-MM-dd HH:mm:ss).")]
    public static string GetCurrentDateTime()
        => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

    [Description("Returns the current UTC date and time in ISO 8601 format.")]
    public static string GetCurrentUtcDateTime()
        => DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + " UTC";

    [Description("Returns the full day of the week name (e.g. 'Monday') for a given date string (expected format: yyyy-MM-dd).")]
    public static string GetDayOfWeek(string date)
    {
        if (!DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return $"Error: Could not parse date '{date}'. Use format yyyy-MM-dd.";
        return parsed.DayOfWeek.ToString();
    }

    [Description("Adds a specified number of days to a date (yyyy-MM-dd) and returns the resulting date as yyyy-MM-dd.")]
    public static string AddDays(string date, int days)
    {
        if (!DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return $"Error: Could not parse date '{date}'. Use format yyyy-MM-dd.";
        return parsed.AddDays(days).ToString("yyyy-MM-dd");
    }

    [Description("Returns the number of days between two dates (date1 and date2), both in yyyy-MM-dd format. Result is positive if date2 is after date1.")]
    public static string DaysBetween(string date1, string date2)
    {
        if (!DateTime.TryParse(date1, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d1))
            return $"Error: Could not parse '{date1}'.";
        if (!DateTime.TryParse(date2, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d2))
            return $"Error: Could not parse '{date2}'.";
        return ((d2 - d1).Days).ToString();
    }

    [Description("Returns the week number of the year for a given date (yyyy-MM-dd) using ISO 8601 rules.")]
    public static string GetWeekNumber(string date)
    {
        if (!DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return $"Error: Could not parse date '{date}'.";
        var cal = CultureInfo.InvariantCulture.Calendar;
        return cal.GetWeekOfYear(parsed, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday).ToString();
    }

    [Description("Formats a date (yyyy-MM-dd) using a custom .NET format string (e.g. 'MMMM dd, yyyy').")]
    public static string FormatDate(string date, string format)
    {
        if (!DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return $"Error: Could not parse date '{date}'.";
        try { return parsed.ToString(format); }
        catch (FormatException ex) { return $"Error: Invalid format string. {ex.Message}"; }
    }
}
