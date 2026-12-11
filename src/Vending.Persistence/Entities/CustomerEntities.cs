namespace Vending.Persistence.Entities;

/// <summary>
/// A customer account, downloaded from the central database (SMOCLI) at its first login on this kiosk.
/// <see cref="Balance"/> is the balance in this shop: this database is the reference, SMOCLI a mirror.
/// </summary>
public sealed class CustomerEntity
{
    public int Id { get; set; }
    /// <summary>Id of the account in SMOCLI (CLIENT.NUMERO_IDEN), needed to mirror the balance.</summary>
    public int? RemoteId { get; set; }
    /// <summary>Number in the account's QR code (CLIENT.NUMEROCARTE), upper case.</summary>
    public string CardNumber { get; set; } = "";
    /// <summary>SHA-256 of the code (CLIENT.CODECARTE) asked before using the balance; null = no code.</summary>
    public string? PinHash { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public DateOnly? BirthDate { get; set; }
    public decimal Balance { get; set; }
    /// <summary>Balance SMOCLI holds as far as we know; different from <see cref="Balance"/> = still to send.</summary>
    public decimal? SyncedBalance { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastVisitAt { get; set; }
}

/// <summary>Every change of a customer's balance here: sale paid with the balance, change not given back…</summary>
public sealed class CustomerMovementEntity
{
    public long Id { get; set; }
    public int CustomerId { get; set; }
    public DateTimeOffset At { get; set; }
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }
    public string Reason { get; set; } = "";
    public Guid? SaleId { get; set; }
}
