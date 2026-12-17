using Vending.Domain.Common;
using Vending.Domain.Pricing;

namespace Vending.Domain.Catalog;

public sealed class Product
{
    public const int MaxAssociatedProducts = 3;

    private readonly List<int> _associatedProductIds = [];

    public required int Id { get; init; }
    public required LocalizedText Name { get; init; }
    public LocalizedText? Description { get; init; }
    public required int CategoryId { get; init; }

    /// <summary>Optional second category: the product is shown in both.</summary>
    public int? SecondCategoryId { get; init; }

    public bool IsInCategory(int categoryId) => CategoryId == categoryId || SecondCategoryId == categoryId;
    public string? Barcode { get; init; }
    public IReadOnlyList<string> ImagePaths { get; init; } = [];

    /// <summary>Buying price excluding VAT (for margin reporting only, never shown to the customer).</summary>
    public decimal PurchasePriceExclVat { get; init; }

    /// <summary>Normal selling price including VAT, before discount or happy hour.</summary>
    public required decimal SalePriceInclVat { get; init; }
    public required VatRate Vat { get; init; }

    /// <summary>Permanent discount configured on the product (flat or percentage).</summary>
    public Discount? Discount { get; init; }

    /// <summary>Amount credited to the customer's account per unit bought while logged in.</summary>
    public decimal RecreditAmount { get; init; }

    /// <summary>Minimum age to buy (ICU Lite / Multi24sur7 check). Null means unrestricted.</summary>
    public int? MinimumAge { get; init; }

    public bool IsPerishable { get; init; }

    /// <summary>Microwave heating time to offer after dispensing. Null = no microwave.</summary>
    public TimeSpan? MicrowaveDuration { get; init; }

    /// <summary>Heavy/fragile: dispensed first and never multi-dispensed with others (JSD op 155 data 7).</summary>
    public bool IsHeavyOrFragile { get; init; }

    public DispenseSettings? DispenseOverride { get; init; }

    public bool IsActive { get; init; } = true;

    /// <summary>Up to three products suggested before payment when this product is in the cart.</summary>
    public IReadOnlyList<int> AssociatedProductIds
    {
        get => _associatedProductIds;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            var distinct = value.Distinct().Where(id => id != Id).ToList();
            if (distinct.Count > MaxAssociatedProducts)
                throw new ArgumentException($"A product can have at most {MaxAssociatedProducts} associated products.", nameof(value));
            _associatedProductIds = distinct;
        }
    }
}

/// <summary>JSD dispense parameters: speed 0–21 (20 = auto-adjust on V8), post-dispense run time in tenths of a second.</summary>
public sealed record DispenseSettings(int Speed, int PostDispenseTenths);
