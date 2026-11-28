using Vending.Domain.Common;

namespace Vending.Domain.Catalog;

public sealed class Category
{
    public required int Id { get; init; }
    public required LocalizedText Name { get; init; }
    public int? ParentId { get; init; }
    public int SortOrder { get; init; }
    public string? ImagePath { get; init; }
    public bool IsVisible { get; init; } = true;
}
