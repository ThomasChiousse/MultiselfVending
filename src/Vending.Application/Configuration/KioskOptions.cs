namespace Vending.Application.Configuration;

/// <summary>
/// Everything one payment module needs to start: replaces mach.ini (see docs/CONFIGURATION.md for the mapping).
/// Bound from the "Kiosk" section. Values the backoffice manages are pushed down by the API and override this file.
/// Secrets (PAX bridge token, API key) are NOT stored here: they come from the Windows credential store / environment.
/// </summary>
public sealed class KioskOptions
{
    public const string Section = "Kiosk";

    public ShopOptions Shop { get; init; } = new();
    public FeatureOptions Features { get; init; } = new();
    public JsdOptions Jsd { get; init; } = new();
    public DispensingOptions Dispensing { get; init; } = new();
    public PaymentOptions Payment { get; init; } = new();
    public QrScannerOptions QrScanner { get; init; } = new();
    public AgeCheckOptions AgeCheck { get; init; } = new();
    public GpioOptions Gpio { get; init; } = new();
    public ReceiptOptions Receipt { get; init; } = new();
    public LocalizationOptions Localization { get; init; } = new();
    public HomeScreenOptions HomeScreen { get; init; } = new();
    public StockOptions Stock { get; init; } = new();
    public MediaOptions Media { get; init; } = new();
}

/// <summary>Where catalogue pictures live on the kiosk (synced from the backoffice; product/category image paths are relative to it).</summary>
public sealed class MediaOptions
{
    public string ImageFolder { get; init; } = "media/images";
}

/// <summary>"Database" section: local SQL Server in production, SQLite file for demo/simulator mode.</summary>
public sealed class DatabaseOptions
{
    public const string Section = "Database";
    /// <summary>"SqlServer" or "Sqlite".</summary>
    public string Provider { get; init; } = "SqlServer";
    public string ConnectionString { get; init; } = "Server=.\\SQLEXPRESS;Database=Vending;Trusted_Connection=True;TrustServerCertificate=True";
    /// <summary>Fill an empty database with the demo catalogue (simulator mode only).</summary>
    public bool SeedDemoData { get; init; }
}

public sealed class ShopOptions
{
    /// <summary>Identifier of this payment module in the backoffice.</summary>
    public string PaymentModuleId { get; init; } = "";
    public string Name { get; init; } = "";
    public string ApiBaseUrl { get; init; } = "";
    /// <summary>Operator logo shown top-left (200×70), relative to the kiosk folder. Empty = placeholder.</summary>
    public string LogoPath { get; init; } = "media/shop-logo.png";
}

/// <summary>On/off switches. A disabled feature's services are not even registered.</summary>
public sealed class FeatureOptions
{
    public bool Menus { get; init; } = true;
    public bool Recommendations { get; init; } = true;
    public bool HappyHours { get; init; } = true;
    public bool CustomerAccounts { get; init; } = true;
    public bool Microwave { get; init; }
    public bool Laundry { get; init; }
    public bool HomeVideos { get; init; } = true;
    public bool RemoteCommands { get; init; } = true;
}

public sealed class JsdOptions
{
    /// <summary>"COM1", or "Simulator" to run without hardware.</summary>
    public string Port { get; init; } = "COM1";
    public IReadOnlyList<MachineOptions> Machines { get; init; } = [new MachineOptions()];
}

public sealed class MachineOptions
{
    public int Number { get; init; }
    public decimal TemperatureSetpoint { get; init; } = 5m;
    public bool CoolUnitOn { get; init; } = true;
    public bool LightOn { get; init; } = true;
}

public sealed class DispensingOptions
{
    /// <summary>0–21; 20 = auto-adjust on V8. Products can override.</summary>
    public int DefaultSpeed { get; init; } = 20;
    public int DefaultPostDispenseTenths { get; init; } = 1;
    public int MaxConcurrentDispenses { get; init; } = 10;
    /// <summary>Elevator wait in collection position, 1–10 min (JSD op 107).</summary>
    public int CollectionWaitMinutes { get; init; } = 1;
    public bool ElevatorUpper { get; init; }
    public int ElevatorAdjustMilliseconds { get; init; }
    public bool BlinkLightAfterSale { get; init; }
}

public sealed class PaymentOptions
{
    public bool Card { get; init; } = true;
    /// <summary>Payment from the customer's account balance (old "CP").</summary>
    public bool Account { get; init; } = true;
    public bool Cash { get; init; }

    /// <summary>"Ingenico", "PaxMpa" or "Simulator".</summary>
    public string Terminal { get; init; } = "Ingenico";
    public string IngenicoPort { get; init; } = "COM2";
    public string PaxHost { get; init; } = "";
    public int PaxPort { get; init; } = 5050;
    public string? PaxCollectInstanceName { get; init; }

    /// <summary>Daily télécollecte time (local).</summary>
    public TimeOnly SettlementTime { get; init; } = new(3, 0);

    /// <summary>"Cf7000" or "Simulator".</summary>
    public string CoinChanger { get; init; } = "Cf7000";

    /// <summary>Smallest coin the changer gives back.</summary>
    public decimal CashChangeStep { get; init; } = 0.05m;
}

public sealed class QrScannerOptions
{
    /// <summary>"Serial" (dedicated COM port) or "Keyboard" (scanner typing into the app).</summary>
    public string Mode { get; init; } = "Keyboard";
    public string? Port { get; init; }
    /// <summary>Keyboard-wedge scanners set to QWERTY type wrong characters on an AZERTY Windows; we remap them.</summary>
    public bool ScannerIsQwerty { get; init; } = true;
    public int ExpectedLength { get; init; } = 14;
}

public sealed class AgeCheckOptions
{
    public bool IcuLite { get; init; }
    public string? IcuAddress { get; init; }
    /// <summary>ICU estimates must exceed the legal age by a margin (old AgeMiniICU=20 for 18+).</summary>
    public int IcuEstimatedAgeThreshold { get; init; } = 20;
    public int IcuMaxAttempts { get; init; } = 3;
    /// <summary>Accept a Multi24sur7 QR code as proof of age.</summary>
    public bool Multi24Qr { get; init; } = true;
}

public sealed class GpioOptions
{
    public IReadOnlyList<PicoBoardOptions> Boards { get; init; } = [];
    public int MicrowavePin { get; init; }
    public string? MicrowaveBoard { get; init; }
    public TimeSpan MicrowaveUnlockDuration { get; init; } = TimeSpan.FromSeconds(90);
}

public sealed class PicoBoardOptions
{
    public string Name { get; init; } = "";
    public string Port { get; init; } = "";
}

public sealed class ReceiptOptions
{
    public bool PrinterInstalled { get; init; } = true;
    /// <summary>Print without asking (old sortie_defaut).</summary>
    public bool PrintByDefault { get; init; }
    public string ShopSign { get; init; } = "";
    public IReadOnlyList<string> AddressLines { get; init; } = [];
    public string Phone { get; init; } = "";
    public string Siret { get; init; } = "";
}

public sealed class LocalizationOptions
{
    public string DefaultCulture { get; init; } = "fr-FR";
    public IReadOnlyList<string> Available { get; init; } = ["fr-FR", "en-GB"];
}

public sealed class HomeScreenOptions
{
    /// <summary>Idle time on the home screen before the video loop starts (old TimerVideoPromo).</summary>
    public int IdleSecondsBeforeVideos { get; init; } = 30;
    /// <summary>Folder with the home-screen videos (synced from the backoffice), played in name order.</summary>
    public string VideoFolder { get; init; } = "videos";

    /// <summary>An unfinished order is abandoned after this much inactivity.</summary>
    public int SessionTimeoutSeconds { get; init; } = 90;
}

public sealed class StockOptions
{
    /// <summary>Alert the backoffice when a product's reachable stock goes below this (old STOCK MINI).</summary>
    public int LowStockThreshold { get; init; } = 5;
}
