using Microsoft.Extensions.Logging;
using Vending.Domain.Stock;

namespace Vending.Kiosk.Core.Infrastructure;

/// <summary>
/// Notable kiosk events, written to the monthly log files (and anywhere else logging goes).
/// Hardware drivers, payments and dispensing log through their own loggers.
/// </summary>
public static partial class KioskLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Kiosk started: {Products} products, {Channels} channels, {Recovered} sale(s) recovered")]
    public static partial void Started(this ILogger logger, int products, int channels, int recovered);

    [LoggerMessage(Level = LogLevel.Information, Message = "Order started")]
    public static partial void OrderStarted(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Back to home screen ({Reason})")]
    public static partial void BackHome(this ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Card sale {Status}: charged {Charged} €, refunded {Refunded} € — {CollectFrom}")]
    public static partial void CardSaleFinished(this ILogger logger, Vending.Application.Sales.CardSaleStatus status, decimal charged, decimal refunded, string? collectFrom);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cash sale {Status}: charged {Charged} €, refunded {Refunded} €, owed {Owed} € — {CollectFrom}")]
    public static partial void CashSaleFinished(this ILogger logger, Vending.Application.Sales.CashSaleStatus status, decimal charged, decimal refunded, decimal owed, string? collectFrom);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment not completed: {Reason}")]
    public static partial void PaymentProblem(this ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Machine {Machine} door {State}")]
    public static partial void Door(this ILogger logger, int machine, string state);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager screen opened on machine {Machine}")]
    public static partial void ManagerOpened(this ILogger logger, int machine);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Manager screen closed after {Seconds} s without a touch")]
    public static partial void ManagerTimedOut(this ILogger logger, int seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: machine {Machine} setpoint {Setpoint} °C, cooling {Cooling}")]
    public static partial void TemperatureSet(this ILogger logger, int machine, decimal setpoint, string cooling);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} +{Quantity} × product {ProductId} behind (best before {ExpiresOn})")]
    public static partial void StockLoaded(this ILogger logger, ChannelAddress channel, int productId, int quantity, DateOnly? expiresOn);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} batch {Index} quantity set to {Quantity}")]
    public static partial void StockQuantity(this ILogger logger, ChannelAddress channel, int index, int quantity);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} batch {Index} best before set to {ExpiresOn}")]
    public static partial void StockExpiry(this ILogger logger, ChannelAddress channel, int index, DateOnly? expiresOn);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} batch {Index} removed")]
    public static partial void StockRemoved(this ILogger logger, ChannelAddress channel, int index);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} emptied")]
    public static partial void StockCleared(this ILogger logger, ChannelAddress channel);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} blocked = {Blocked}")]
    public static partial void ChannelBlocked(this ILogger logger, ChannelAddress channel, bool blocked);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Manager: channel layout machine {Machine} tray {Tray}: before [{Before}] → after [{After}]")]
    public static partial void TrayLayoutChanged(this ILogger logger, int machine, int tray, string before, string after);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: test dispense on {Channel}: {Outcome} ({Detail})")]
    public static partial void TestDispense(this ILogger logger, ChannelAddress channel, Vending.Hardware.Abstractions.Dispensing.DispenseOutcome outcome, string detail);
}
