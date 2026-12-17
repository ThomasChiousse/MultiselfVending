namespace Vending.Persistence.Entities;

// Persistence model. Kept separate from the domain: the domain stays free of EF concerns, and the
// backoffice API can evolve the schema without touching business rules. Mapping lives in the stores.

/// <summary>Text per culture ("fr" → "Eau", "en" → "Water"), stored as one JSON column.</summary>
public sealed class Translations : Dictionary<string, string>
{
    public Translations() : base(StringComparer.OrdinalIgnoreCase) { }
    public Translations(IDictionary<string, string> values) : base(values, StringComparer.OrdinalIgnoreCase) { }
}

public sealed class VatRateEntity
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public decimal Percent { get; set; }
}

public sealed class CategoryEntity
{
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public Translations Name { get; set; } = [];
    public int SortOrder { get; set; }
    public string? ImagePath { get; set; }
    public bool IsVisible { get; set; } = true;
}

public enum DiscountKindEntity { None = 0, Flat = 1, Percent = 2 }

public sealed class ProductEntity
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    /// <summary>Optional second category (the product is listed in both).</summary>
    public int? SecondCategoryId { get; set; }
    public string? Barcode { get; set; }
    public Translations Name { get; set; } = [];
    public Translations? Description { get; set; }
    public List<string> ImagePaths { get; set; } = [];
    public decimal PurchasePriceExclVat { get; set; }
    public decimal SalePriceInclVat { get; set; }
    public int VatRateId { get; set; }
    public VatRateEntity? VatRate { get; set; }
    public DiscountKindEntity DiscountKind { get; set; }
    public decimal DiscountValue { get; set; }
    public decimal RecreditAmount { get; set; }
    public int? MinimumAge { get; set; }
    public bool IsPerishable { get; set; }
    public int? MicrowaveSeconds { get; set; }
    public bool IsHeavyOrFragile { get; set; }
    public int? DispenseSpeed { get; set; }
    public int? PostDispenseTenths { get; set; }
    public bool IsActive { get; set; } = true;
    public List<ProductAssociationEntity> Associations { get; set; } = [];
}

/// <summary>Up to three products suggested when <see cref="ProductId"/> is in the cart.</summary>
public sealed class ProductAssociationEntity
{
    public int ProductId { get; set; }
    public int AssociatedProductId { get; set; }
    public int SortOrder { get; set; }
}

public sealed class GlobalRecommendationEntity
{
    public int ProductId { get; set; }
    public int SortOrder { get; set; }
}

public sealed class HappyHourEntity
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public decimal Percent { get; set; }
    /// <summary>Bit per <see cref="DayOfWeek"/>: Sunday = 1, Monday = 2, ... Saturday = 64.</summary>
    public int DaysMask { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public bool IsEnabled { get; set; } = true;
    public List<HappyHourProductEntity> Products { get; set; } = [];
}

public sealed class HappyHourProductEntity
{
    public int HappyHourId { get; set; }
    public int ProductId { get; set; }
}

public sealed class MenuEntity
{
    public int Id { get; set; }
    public Translations Name { get; set; } = [];
    public Translations? Description { get; set; }
    public decimal PriceInclVat { get; set; }
    public string? ImagePath { get; set; }
    public bool IsActive { get; set; } = true;
    public List<MenuStepEntity> Steps { get; set; } = [];
}

public sealed class MenuStepEntity
{
    public int Id { get; set; }
    public int MenuId { get; set; }
    public Translations Name { get; set; } = [];
    public int SortOrder { get; set; }
    public int MinChoices { get; set; } = 1;
    public int MaxChoices { get; set; } = 1;
    public List<MenuOptionEntity> Options { get; set; } = [];
}

public sealed class MenuOptionEntity
{
    public int MenuStepId { get; set; }
    public int ProductId { get; set; }
    public decimal Supplement { get; set; }
}
