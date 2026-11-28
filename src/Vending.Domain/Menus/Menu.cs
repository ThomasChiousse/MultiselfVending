using Vending.Domain.Common;

namespace Vending.Domain.Menus;

/// <summary>
/// A formula set up by the operator, e.g. "Formule midi" = starter + main + dessert + drink.
/// The customer pays <see cref="PriceInclVat"/> plus the supplement of each option picked.
/// </summary>
public sealed class Menu
{
    public required int Id { get; init; }
    public required LocalizedText Name { get; init; }
    public LocalizedText? Description { get; init; }
    public required decimal PriceInclVat { get; init; }
    public string? ImagePath { get; init; }
    public bool IsActive { get; init; } = true;
    public required IReadOnlyList<MenuStep> Steps { get; init; }
}

/// <summary>One choice the customer makes, e.g. "Boisson". MinChoices = 0 makes the step optional.</summary>
public sealed class MenuStep
{
    public required int Id { get; init; }
    public required LocalizedText Name { get; init; }
    public int SortOrder { get; init; }
    public int MinChoices { get; init; } = 1;
    public int MaxChoices { get; init; } = 1;
    public required IReadOnlyList<MenuOption> Options { get; init; }
}

/// <summary>A product offered in a step, with an optional extra charge (e.g. Red Bull +0.50 €).</summary>
public sealed record MenuOption(int ProductId, decimal Supplement = 0m);

public sealed record MenuChoice(int StepId, int ProductId);

public sealed class MenuSelectionException(string message) : Exception(message);

public static class MenuRules
{
    /// <summary>Checks a customer's picks against the menu and returns the total price including supplements.</summary>
    public static decimal Validate(Menu menu, IReadOnlyCollection<MenuChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(choices);
        if (!menu.IsActive) throw new MenuSelectionException($"Menu {menu.Id} is not active.");

        var steps = menu.Steps.ToDictionary(s => s.Id);
        foreach (var unknown in choices.Where(c => !steps.ContainsKey(c.StepId)))
            throw new MenuSelectionException($"Step {unknown.StepId} is not part of menu {menu.Id}.");

        var total = menu.PriceInclVat;
        foreach (var step in menu.Steps)
        {
            var picked = choices.Where(c => c.StepId == step.Id).ToList();
            if (picked.Count < step.MinChoices || picked.Count > step.MaxChoices)
                throw new MenuSelectionException(
                    $"Step {step.Id} needs between {step.MinChoices} and {step.MaxChoices} choices, got {picked.Count}.");
            foreach (var choice in picked)
            {
                var option = step.Options.FirstOrDefault(o => o.ProductId == choice.ProductId)
                    ?? throw new MenuSelectionException($"Product {choice.ProductId} is not offered in step {step.Id}.");
                total += option.Supplement;
            }
        }
        return MoneyMath.RoundCents(total);
    }
}
