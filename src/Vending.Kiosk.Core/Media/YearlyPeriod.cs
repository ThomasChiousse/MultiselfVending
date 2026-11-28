namespace Vending.Kiosk.Core.Media;

/// <summary>A period repeated every year, as MMdd values (1201 → 1231; 1215 → 0106 crosses the new year).</summary>
public static class YearlyPeriod
{
    /// <summary>True when <paramref name="today"/> is in the period, bounds included. No bounds = all year.</summary>
    public static bool Contains(int? from, int? until, DateOnly today)
    {
        if (from is null && until is null) return true;
        var day = today.Month * 100 + today.Day;
        var start = from ?? 101;
        var end = until ?? 1231;
        return start <= end ? day >= start && day <= end : day >= start || day <= end;
    }

    /// <summary>Valid MMdd value (29 February allowed).</summary>
    public static bool IsValid(int? value) =>
        value is null || (value / 100 is >= 1 and <= 12 && value % 100 >= 1 && value % 100 <= DateTime.DaysInMonth(2024, value.Value / 100));
}
