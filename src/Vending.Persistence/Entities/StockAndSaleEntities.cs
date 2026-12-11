namespace Vending.Persistence.Entities;

public sealed class ChannelEntity
{
    public int Id { get; set; }
    public int Machine { get; set; }
    public int Tray { get; set; }
    public int Channel { get; set; }
    public bool IsBlocked { get; set; }

    /// <summary>
    /// False once channel detection found it unplugged. The row is kept (past sales and movements refer to it)
    /// and comes back if the channel is plugged again.
    /// </summary>
    public bool IsPresent { get; set; } = true;

    /// <summary>Front (position 0) first.</summary>
    public List<StockBatchEntity> Batches { get; set; } = [];
}

public sealed class StockBatchEntity
{
    public int Id { get; set; }
    public int ChannelId { get; set; }
    public int Position { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    public DateOnly? ExpiresOn { get; set; }
}

public enum StockMovementReason { Sale = 1, Refill = 2, Ejection = 3, Correction = 4, ChannelRemoved = 5 }

/// <summary>Append-only log of every stock change: what the backoffice syncs and audits.</summary>
public sealed class StockMovementEntity
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; }
    public int ChannelId { get; set; }
    public int ProductId { get; set; }
    public int Delta { get; set; }
    public StockMovementReason Reason { get; set; }
    public Guid? SaleId { get; set; }
    public Guid? DispenseAttemptId { get; set; }
    public bool Synced { get; set; }
}

public sealed class SaleEntity
{
    public Guid Id { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int Status { get; set; }
    public int PaymentMethod { get; set; }
    public decimal Total { get; set; }
    public decimal Charged { get; set; }
    public decimal Refunded { get; set; }
    public int? CustomerId { get; set; }
    /// <summary>Part of the total the customer chose to pay with their balance (the rest by card / cash).</summary>
    public decimal BalancePart { get; set; }
    /// <summary>What was actually taken from the balance once dispensing was over.</summary>
    public decimal BalanceCharged { get; set; }
    public string? AuthorizationReference { get; set; }
    public decimal AuthorizedAmount { get; set; }
    public string? TransactionId { get; set; }
    public string? CustomerReceipt { get; set; }
    public string? MerchantReceipt { get; set; }
    public string? Note { get; set; }
    public bool Synced { get; set; }
    public List<SaleLineEntity> Lines { get; set; } = [];
    public List<SaleUnitEntity> Units { get; set; } = [];
    public List<DispenseAttemptEntity> Attempts { get; set; } = [];
}

public sealed class SaleLineEntity
{
    public int Id { get; set; }
    public Guid SaleId { get; set; }
    public Guid LineId { get; set; }
    public int? ProductId { get; set; }
    public int? MenuId { get; set; }
    public required string Label { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal RegularUnitPrice { get; set; }
    /// <summary>Regular / ProductDiscount / HappyHour.</summary>
    public int PriceReason { get; set; }
    public decimal Total { get; set; }
}

/// <summary>One physical unit and its share of the price: basis for VAT reporting and refunds.</summary>
public sealed class SaleUnitEntity
{
    public int Id { get; set; }
    public Guid SaleId { get; set; }
    public Guid LineId { get; set; }
    public int ProductId { get; set; }
    public decimal Amount { get; set; }
    public decimal VatPercent { get; set; }
}

public sealed class DispenseAttemptEntity
{
    public Guid Id { get; set; }
    public Guid? SaleId { get; set; }
    public int ProductId { get; set; }
    public int ChannelId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public string? Token { get; set; }
    public DateTimeOffset? LeftChannelAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>Null while in flight.</summary>
    public int? Outcome { get; set; }
    public bool ChannelUnusable { get; set; }
    public string? Detail { get; set; }
}

/// <summary>Machine temperature sampled every few minutes, for the backoffice's monitoring curves.</summary>
public sealed class TemperatureReadingEntity
{
    public long Id { get; set; }
    public int Machine { get; set; }
    public DateTimeOffset At { get; set; }
    public decimal? Temperature { get; set; }
    public decimal? Setpoint { get; set; }
    public bool? CoolUnitOn { get; set; }
    public bool DoorOpen { get; set; }
    public bool Synced { get; set; }
}
