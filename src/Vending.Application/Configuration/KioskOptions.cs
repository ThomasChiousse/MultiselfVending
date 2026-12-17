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
    public MonitoringOptions Monitoring { get; init; } = new();
    public AccountOptions Accounts { get; init; } = new();
}

/// <summary>
/// Customer accounts (switched on with <c>Features:CustomerAccounts</c>): login with the QR code of the account,
/// balance per shop. Accounts are created in the customers' web app and stored in the central database (SMOCLI).
/// </summary>
public sealed class AccountOptions
{
    /// <summary>How often balances changed here are sent again to SMOCLI when it was unreachable.</summary>
    public int SyncMinutes { get; init; } = 5;

    /// <summary>Wrong codes allowed before the balance is locked for the rest of the visit.</summary>
    public int MaxPinAttempts { get; init; } = 3;

    public SmocliOptions Smocli { get; init; } = new();
}

/// <summary>Central customer database. Credentials belong in appsettings.local.json (never committed).</summary>
public sealed class SmocliOptions
{
    /// <summary>Web API (token + shop id).</summary>
    public string ApiBaseUrl { get; init; } = "https://www.vs2app.com:1512";
    public string ApiUser { get; init; } = "";
    public string ApiPassword { get; init; } = "";

    /// <summary>This kiosk's identifier, sent to the API (api/Info/GetMag?id=…) to get its shop id in SMOCLI.</summary>
    public string ShopCode { get; init; } = "";

    /// <summary>Shop id in SMOCLI (IDEN_MAGASIN). Empty = asked to the API with <see cref="ShopCode"/>.</summary>
    public string StoreId { get; init; } = "";

    /// <summary>SQL Server connection string of the SMOCLI database. Empty = no central database (local accounts only).</summary>
    public string ConnectionString { get; init; } = "";
}

public sealed class MonitoringOptions
{
    /// <summary>Interval between two temperature records per machine (backoffice curves). 0 = off.</summary>
    public int TemperatureLogMinutes { get; init; } = 10;
}

/// <summary>Where catalogue pictures live on the kiosk (synced from the backoffice; product/category image paths are relative to it).</summary>
public sealed class MediaOptions
{
    public string ImageFolder { get; init; } = "media/images";
    /// <summary>How often missing pictures / videos are looked for on the media server (FTP). 0 = only at start-up.</summary>
    public int SyncMinutes { get; init; } = 15;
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
    /// <summary>Customers can log in with their account (QR code) and use their balance. Off unless the shop accepts it.</summary>
    public bool CustomerAccounts { get; init; }
    /// <summary>
    /// Customers create their account themselves in the mobile / web app ("Comment créer un compte" is shown).
    /// Off: the shop manager creates accounts in the backoffice, and the kiosk says so.
    /// </summary>
    public bool MobileApp { get; init; } = true;
    public bool Microwave { get; init; }
    public bool Laundry { get; init; }
    public bool HomeVideos { get; init; } = true;
    public bool RemoteCommands { get; init; } = true;
}

public sealed class JsdOptions
{
    /// <summary>"COM1", or "Simulator" to run without hardware.</summary>
    public string Port { get; init; } = "COM1";
    /// <summary>
    /// Machines behind the JSD. Empty by default because the configuration binder appends to an initialised
    /// list (a default entry would be duplicated); start-up falls back to machine 0 when empty.
    /// </summary>
    public IReadOnlyList<MachineOptions> Machines { get; init; } = [];

    /// <summary>Configured machines, or machine 0 when none is configured.</summary>
    public IReadOnlyList<MachineOptions> MachinesOrDefault => Machines.Count > 0 ? Machines : [new MachineOptions()];

    public string LabelOf(int machine) =>
        MachinesOrDefault.FirstOrDefault(m => m.Number == machine)?.Label ?? $"Machine {machine + 1}";
}

public sealed class MachineOptions
{
    public int Number { get; init; }

    /// <summary>Name shown to customers ("where are my products") and managers. Default "Machine {Number + 1}".</summary>
    public string? Label { get; init; }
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

    /// <summary>
    /// True (default): a channel whose product did not fall is taken out of service until a refill or reset.
    /// False: it stays on sale (a slightly stuck product often falls at the next sale); it is only skipped for the
    /// rest of the current sale. A channel that is not connected or not configured is blocked either way.
    /// </summary>
    public bool BlockChannelAfterFailure { get; init; } = true;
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
    /// <summary>The Ingenico DLL's own log (its "ChangementLog"), relative to the kiosk folder; empty = off.</summary>
    public string IngenicoDllLog { get; init; } = "logs/ingenico-dll.txt";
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

/// <summary>QR code reader used to log customers in (with <c>Features:CustomerAccounts</c>).</summary>
public sealed class QrScannerOptions
{
    /// <summary>
    /// "Serial": reader on a COM / virtual COM port (<see cref="Port"/>), each code ended by CR or LF; if the port
    /// cannot be opened at start-up (or no port is set), the reader is used in keyboard mode instead.
    /// "Keyboard": reader typing like a keyboard. "Simulator": codes typed in the developer panel.
    /// "None" (default): no reader, the code is typed on screen.
    /// </summary>
    public string Mode { get; init; } = "None";
    public string? Port { get; init; }
    public int BaudRate { get; init; } = 9600;
    /// <summary>Keyboard mode: the reader is set to QWERTY and Windows to AZERTY, so its characters are translated back.</summary>
    public bool ScannerIsQwerty { get; init; } = true;
}

/// <summary>
/// Age-restricted products (<c>MinimumAge</c>) can be added only by a logged-in customer (age checked when the
/// account was created) or after the ICU camera estimated the customer's age.
/// </summary>
public sealed class AgeCheckOptions
{
    /// <summary>The kiosk has an ICU / ICU Lite camera.</summary>
    public bool IcuLite { get; init; }
    /// <summary>IP address of the ICU on the local network; "Simulator" = age chosen in the developer panel.</summary>
    public string? IcuAddress { get; init; }
    /// <summary>HTTPS (port 44345) instead of HTTP (port 8060).</summary>
    public bool IcuUseHttps { get; init; }
    /// <summary>API credentials set on the ICU (factory values; real ones in appsettings.local.json).</summary>
    public string IcuUser { get; init; } = "apiuser";
    public string IcuPassword { get; init; } = "apipassword";
    /// <summary>
    /// ICU estimates must exceed the legal age by a margin (old AgeMiniICU=20 for 18+): a product for 18+ needs an
    /// estimate of at least this value; for another legal age the same margin is added.
    /// </summary>
    public int IcuEstimatedAgeThreshold { get; init; } = 20;
    /// <summary>Scans the customer can start from the age popup during one visit.</summary>
    public int IcuMaxAttempts { get; init; } = 3;
    /// <summary>Length of a scan started from the age popup (the previous kiosk used 6.6 s).</summary>
    public double IcuScanSeconds { get; init; } = 6.6;
    /// <summary>Silent scan when an order starts (home → catalogue). 0 = none.</summary>
    public double IcuBackgroundScanSeconds { get; init; } = 4;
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
    /// <summary>Languages offered (empty = French and English). Not initialised: the binder would append to it.</summary>
    public IReadOnlyList<string> Available { get; init; } = [];
}

public sealed class HomeScreenOptions
{
    /// <summary>Pause on the home screen before a video, and between two videos (old TimerVideoPromo).</summary>
    public int SecondsBetweenVideos { get; init; } = 30;
    /// <summary>Folder with the home-screen videos (synced from the backoffice), played in name order.</summary>
    public string VideoFolder { get; init; } = "videos";

    /// <summary>Without any touch for this long, the kiosk asks "are you still there?".</summary>
    public int InactivitySeconds { get; init; } = 60;

    /// <summary>Countdown of the "are you still there?" popup before going back home.</summary>
    public int StillThereSeconds { get; init; } = 10;

    /// <summary>Thanks screen before going home: everything dispensed / something went wrong.</summary>
    public int ThanksSecondsSuccess { get; init; } = 5;

    /// <summary>The manager screen closes itself after this long without a touch (a forgotten manager
    /// screen let customers dispense for free).</summary>
    public int ManagerInactivitySeconds { get; init; } = 240;
    public int ThanksSecondsProblem { get; init; } = 15;
}

public sealed class StockOptions
{
    /// <summary>Alert the backoffice when a product's reachable stock goes below this (old STOCK MINI).</summary>
    public int LowStockThreshold { get; init; } = 5;
}
