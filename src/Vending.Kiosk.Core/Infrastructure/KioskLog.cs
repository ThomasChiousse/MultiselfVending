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

    [LoggerMessage(Level = LogLevel.Information, Message = "Catalogue reloaded from the database: {Products} products, {Categories} categories, {Menus} menus")]
    public static partial void CatalogReloaded(this ILogger logger, int products, int categories, int menus);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Catalogue reload failed, keeping the current one: {Error}")]
    public static partial void CatalogReloadFailed(this ILogger logger, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Order started")]
    public static partial void OrderStarted(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cart: {Delta} × {Product} (#{ProductId}) → {Quantity} in cart at {UnitPrice} € — cart total {Total} €")]
    public static partial void CartProduct(this ILogger logger, string delta, string product, int productId, int quantity, decimal unitPrice, decimal total);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cart: {Delta} menu {Menu} (#{MenuId}) [{Choices}] at {Price} € — cart total {Total} €")]
    public static partial void CartMenu(this ILogger logger, string delta, string menu, int menuId, string choices, decimal price, decimal total);

    [LoggerMessage(Level = LogLevel.Information, Message = "Payment method chosen: {Method} for {Total} € ({Units} unit(s), receipt {Receipt})")]
    public static partial void PaymentChosen(this ILogger logger, Vending.Application.Sales.PaymentMethod method, decimal total, int units, bool receipt);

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

    [LoggerMessage(Level = LogLevel.Error, Message = "Manager: {Command} on machine {Machine} failed: {Reason}")]
    public static partial void HardwareCommandFailed(this ILogger logger, string command, int machine, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: machine {Machine} setpoint {Setpoint} °C, cooling {Cooling}")]
    public static partial void TemperatureSet(this ILogger logger, int machine, decimal setpoint, string cooling);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} +{Quantity} × {Product} (#{ProductId}) loaded behind, best before {ExpiresOn} — {Product} in channel: {Before} → {After}")]
    public static partial void StockLoaded(this ILogger logger, ChannelAddress channel, int quantity, string product, int productId, DateOnly? expiresOn, int before, int after);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} {Delta} × {Product} (#{ProductId}, batch {Batch}) — {Product} in channel: {Before} → {After}")]
    public static partial void StockQuantity(this ILogger logger, ChannelAddress channel, string delta, string product, int productId, int batch, int before, int after);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} {Quantity} × {Product} (#{ProductId}) best before {Old} → {New}")]
    public static partial void StockExpiry(this ILogger logger, ChannelAddress channel, int quantity, string product, int productId, DateOnly? old, DateOnly? @new);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} -{Quantity} × {Product} (#{ProductId}) removed — {Product} in channel: {Before} → {After}")]
    public static partial void StockRemoved(this ILogger logger, ChannelAddress channel, int quantity, string product, int productId, int before, int after);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} emptied (was: {Content})")]
    public static partial void StockCleared(this ILogger logger, ChannelAddress channel, string content);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Manager: {Channel} unplugged, stock cleared (was: {Content})")]
    public static partial void ChannelUnplugged(this ILogger logger, ChannelAddress channel, string content);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} plugged (new, empty)")]
    public static partial void ChannelPlugged(this ILogger logger, ChannelAddress channel);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: {Channel} blocked = {Blocked}")]
    public static partial void ChannelBlocked(this ILogger logger, ChannelAddress channel, bool blocked);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Manager: channel layout machine {Machine} tray {Tray}: before [{Before}] → after [{After}]")]
    public static partial void TrayLayoutChanged(this ILogger logger, int machine, int tray, string before, string after);

    [LoggerMessage(Level = LogLevel.Information, Message = "Manager: test dispense on {Channel} ({Product}): {Outcome} ({Detail})")]
    public static partial void TestDispense(this ILogger logger, ChannelAddress channel, string product, Vending.Hardware.Abstractions.Dispensing.DispenseOutcome outcome, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "Age check asked for product #{ProductId} ({MinimumAge}+)")]
    public static partial void AgeCheckAsked(this ILogger logger, int productId, int minimumAge);

    [LoggerMessage(Level = LogLevel.Information, Message = "Age camera ({How}): estimated age {Age}")]
    public static partial void AgeEstimated(this ILogger logger, string how, int? age);

    [LoggerMessage(Level = LogLevel.Information, Message = "Customer #{CustomerId} logged in, balance {Balance} €")]
    public static partial void CustomerLoggedIn(this ILogger logger, int customerId, decimal balance);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Customer #{CustomerId}: wrong code ({Failures} so far)")]
    public static partial void WrongPin(this ILogger logger, int customerId, int failures);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Customer account problem ({What}): {Error}")]
    public static partial void AccountProblem(this ILogger logger, string what, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Customer #{CustomerId}: balance NOT updated (debit {Debit} €, credit {Credit} €, sale {SaleId}): {Error}")]
    public static partial void BalanceNotUpdated(this ILogger logger, int customerId, decimal debit, decimal credit, Guid? saleId, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Account sale {Status}: balance charged {Charged} €, refunded {Refunded} € — {CollectFrom}")]
    public static partial void AccountSaleFinished(this ILogger logger, Vending.Application.Sales.AccountSaleStatus status, decimal charged, decimal refunded, string? collectFrom);
}
