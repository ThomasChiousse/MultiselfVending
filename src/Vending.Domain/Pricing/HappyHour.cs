namespace Vending.Domain.Pricing;

/// <summary>
/// Percentage reduction on chosen products during chosen weekdays and time slot.
/// A slot whose end is before its start runs past midnight (e.g. 22:00 → 02:00); the weekday is the day it starts.
/// </summary>
public sealed class HappyHour
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required decimal Percent { get; init; }
    public required IReadOnlySet<DayOfWeek> Days { get; init; }
    public required TimeOnly Start { get; init; }
    public required TimeOnly End { get; init; }
    public required IReadOnlySet<int> ProductIds { get; init; }
    public DateOnly? ValidFrom { get; init; }
    public DateOnly? ValidUntil { get; init; }
    public bool IsEnabled { get; init; } = true;

    public bool AppliesTo(int productId, DateTime localTime) =>
        IsEnabled && ProductIds.Contains(productId) && IsActiveAt(localTime);

    public bool IsActiveAt(DateTime localTime)
    {
        var time = TimeOnly.FromDateTime(localTime);
        if (Start <= End)
            return Days.Contains(localTime.DayOfWeek) && time >= Start && time < End && InValidity(localTime);

        // Overnight slot: either the evening part of a listed day, or the early part of the day after one.
        if (time >= Start) return Days.Contains(localTime.DayOfWeek) && InValidity(localTime);
        if (time < End)
        {
            var started = localTime.AddDays(-1);
            return Days.Contains(started.DayOfWeek) && InValidity(started);
        }
        return false;
    }

    private bool InValidity(DateTime t)
    {
        var d = DateOnly.FromDateTime(t);
        return (ValidFrom is null || d >= ValidFrom) && (ValidUntil is null || d <= ValidUntil);
    }
}
