# Configuration (replaces `mach.ini`)

Each payment module reads `config/kiosk.json` (sample: [`config/kiosk.sample.json`](../config/kiosk.sample.json)), bound to `KioskOptions`.

- **The local file** only holds what the machine needs to start: ports, device choices and feature switches.
- **Everything else** comes from the backoffice through the API and overrides the file: catalogue, prices, VAT, menus, happy hours, colours, videos and receipt header.
- **Secrets** (PAX bridge token, API key) are **never** in this file. They come from the Windows credential store or environment variables.

## Kept: old key → new setting

| `mach.ini` | New setting | Notes |
|---|---|---|
| `[Hardware] COM-CE` | `Jsd.Port` | `Simulator` runs without hardware |
| `[Hardware] NOMBRE-CE` | `Jsd.Machines[]` | one entry per ES-Plus (0–3) |
| `[Hardware] COM-TPE` | `Payment.IngenicoPort` | |
| `[Hardware] COM-DOUCHETTE`, `DOUCHETTE-COM` | `QrScanner.Mode` / `QrScanner.Port` | `Serial` (COM, keyboard mode if it does not open), `Keyboard`, `Simulator` or `None` |
| `[Douchettes] Qwerty` | `QrScanner.ScannerIsQwerty` | |
| `[SPECIAL] TAILLECODEBARRE` | *(none)* | in keyboard mode a code ends with Enter or a short pause |
| `[Distributeur] NumPoste`, `NomDistri` | `Shop.PaymentModuleId`, `Shop.Name` | |
| `[DistributionV8] Vitesse`, `Delai` | `Dispensing.DefaultSpeed`, `DefaultPostDispenseTenths` | products can override |
| `[DistributionV8] NbDistriMax` | `Dispensing.MaxConcurrentDispenses` | |
| `[DistributionV8] TempsAvantLockBacMin` | `Dispensing.CollectionWaitMinutes` | |
| `[DistributionV8] PositionBac`, `DelaiPositionBacMilli` | `Dispensing.ElevatorUpper`, `ElevatorAdjustMilliseconds` | |
| `[DistributionV8] ClignotementActive` | `Dispensing.BlinkLightAfterSale` | |
| `[DistributionV8] HeavyKeyWord` | *product flag* `IsHeavyOrFragile` | no more keyword in a characteristic value |
| `[Temperature] 0=5` | *(none)* | the JSD keeps each machine's setpoint; the manager screen reads and changes it there |
| `[SPECIAL] lumiere` | `Jsd.Machines[n].LightOn` | |
| `[MONETIQUE] CB`, `CP`, `ESPECE` | `Payment.Card`, `Payment.Account`, `Payment.Cash` | CP = pay from account balance |
| `[ICUSettings] HasICU`, `AgeMiniICU`, `NbEssais` | `AgeCheck.IcuLite`, `IcuEstimatedAgeThreshold`, `IcuMaxAttempts` | the legal age itself is per product (`MinimumAge`) |
| `[MWSettings] GPIO_Actif`, `DelaiOuvertureSec` | `Features.Microwave`, `Gpio.MicrowaveUnlockDuration` | |
| `[Ticket] *`, `sortie_defaut` | `Receipt.*`, `Receipt.PrintByDefault` | |
| `[LANGUE] culture`, `[TRADUCTION]` | `Localization.DefaultCulture`, `Localization.Available` | |
| `[MENU] Actif` | `Features.Menus` | |
| `[STOCK] MINI` | `Stock.LowStockThreshold` | |
| `[SKIN] TimerVideoPromo` | `HomeScreen.SecondsBetweenVideos` | pause before and between home videos |
| `[CouleursInterface]`, `[SKIN] COULEUR` | backoffice (theme) | |
| `[TVA]` | VAT rate table, per product | |
| `[IP] Principal`, `NBD`, `port` | local DB connection string | |

## Dropped

| `mach.ini` | Why |
|---|---|
| `[Distributeur]` mechanical parameters (`PLigne`, `NColonne`, `Ppas`, `Poff`, `Pvitesse`, `Mode`, `SCAN`, `V8`...) | older machine types; the V8 handles its own mechanics |
| `[VS2]`, `[LUIGI]`, `[Spirale]`, `[REGLAGE]`, `[MACTMP]` | other machine types |
| `[MODE EMPLOI]` | vape-liquid notices, not this product line |
| `[Extensions] GPIO`, `PathExeGPIO` | the microwave is now built in (Pico) |
| `[IP] Secondaire` | unused, as noted in the file |
| `[IP] IpSmocli`, `PortSmocli` | customer lookup goes through the API, kiosks no longer reach the general customer DB |
| `[MAIL]` | alerts go through the API / alert service, not SMTP from each kiosk |
| `[Repertoire]` | fixed install layout |
| `[DistributionV8] MasterMode`, `NouvelleInterface`, `[MWSettings] Test_GPIO`, `[Douchettes] Caplock`, `QrCodeC` | legacy switches |
| `[SKIN] BURALISTE`, `TOUSACCESS`, `TOUSLIQUID`, `CUSTOM`, `ADRESSESITEWWW`, `BCA` | previous business, not used here |
| `[WATCHDOG]` | replaced by a Windows service / scheduled-task watchdog (to design) |
| `[RECHARGE]` | account top-up from the kiosk is no longer offered |
| `[CARTE] Prefixe` | no longer used |
| `[Extensions] Casiers`, `PathExeCasiers` | lockers are no longer used (can be added back: the JSD drives them as machine 3) |
| `[DistributionV8] ModeEtudiant` | no longer relevant |
| `[AGE] CARTEOBLIGATOIRE`, `[SPECIAL] BLOACC` | no longer used |

## Failed dispenses

`Dispensing.BlockChannelAfterFailure` (default true): a channel whose product did not fall is taken out of service
until a refill or a reset from the manager screen. Set it to false to keep it on sale (a slightly stuck product
often falls at the next sale): the channel is then only skipped for the rest of the current sale. A channel that is
not connected or whose selection is not configured is blocked either way. The log line of each failed dispense
gives the op. 204 state and, when the machine sends one, its data 4 (e.g. `Failed (9), data 4 = 4 MotorConsumptionError`).

## Customer accounts (SMOCLI)

Off unless `Kiosk:Features:CustomerAccounts` is `true`. Accounts are created (with the age check) in the customers'
web app, in the central SMOCLI database. A customer logs in by showing the account's QR code to the reader, or by
typing the code written under it on the screen keyboard ("Se connecter" on the home screen). The QR code works on
the home, login, catalogue and payment screens. The account's code (PIN, `CODECARTE`) is asked only before the
balance is used; after `Accounts.MaxPinAttempts` wrong codes the balance is locked for the visit.

- **First login on a kiosk**: the account is read from SMOCLI (`CLIENT`, balance of this shop in `CREDIT`) and kept
  in the kiosk database (`Customers`). Next logins work even when SMOCLI is unreachable.
  Only verified accounts (`CLIENT.VERIFIER` = 1 / true / O) can log in; the others get "compte pas encore vérifié".
- **Balance**: per shop, the kiosk database is the reference. Every change (sale with the balance, change the coin
  changer could not give) is written to `CustomerMovements` and copied right away to `CREDIT.MONTANT` in SMOCLI;
  if SMOCLI is unreachable, it is sent again every `Accounts.SyncMinutes`.
- **Paying**: "Payer avec mon solde" when the balance covers the order; otherwise "Utiliser mon solde" and the
  rest by card or cash. Products that do not fall are refunded on the card / in coins first; the balance pays at
  most what was delivered.
- **Shop id in SMOCLI**: `Accounts.Smocli.StoreId` if set, otherwise asked to the API
  (`/TOKEN` with `ApiUser` / `ApiPassword`, then `api/Info/GetMag?id=<ShopCode>`).

Put the credentials in `appsettings.local.json` next to the exe (never committed):

```json
{
  "Kiosk": {
    "Features": { "CustomerAccounts": true },
    "QrScanner": { "Mode": "Serial", "Port": "COM5" },
    "Accounts": {
      "Smocli": {
        "ApiUser": "<API user>",
        "ApiPassword": "<API password>",
        "ShopCode": "<this kiosk's code for GetMag>",
        "ConnectionString": "Server=<host>\\<instance>,<port>;Database=SMOCLI;User Id=<user>;Password=<password>;TrustServerCertificate=True"
      }
    }
  }
}
```

Without `ConnectionString`, only accounts already on this kiosk can log in (a warning is shown at start-up).
The home screen's "Comment créer un compte" page uses two pictures next to the exe:
`media/account/phone.png` and `media/account/qrcode.png` (the web app's QR code); put them in the project's
`src/Vending.Kiosk/media/account/` folder and they are copied at build.

QR code reader (`QrScanner`): with `Mode: "Serial"` the kiosk opens `Port` at start-up; if that fails (or no port
is set) it uses the reader in keyboard mode instead, without retrying the port (the log says which mode is used).
`Mode: "Keyboard"` skips the port. In keyboard mode a code ends with Enter (or a short pause), and
`ScannerIsQwerty` (default true) translates a QWERTY-configured reader typing on an AZERTY Windows.

`Features:MobileApp` (default true): customers create their account in the mobile app, so "Comment créer un
compte" is offered. Set it to false when the manager creates the accounts in the backoffice: the button is hidden
and the kiosk tells the customer to ask the manager.

## Restricted products and the ICU camera

A product with a `MinimumAge` goes to the cart (or opens its sheet) only for a logged-in customer (the age was
checked when the account was created) or a customer whose age the ICU camera estimated. Otherwise a popup offers
"Je détecte mon âge" (camera), "Me connecter" (or a QR code shown to the reader while the popup is open) and
"Comment créer un compte"; once allowed, the add or the sheet goes on by itself.

- When the order starts, a silent scan of `IcuBackgroundScanSeconds` (default 4, 0 = none) runs: a customer
  already in front of the camera never sees the popup.
- A popup scan lasts at most `IcuScanSeconds` (6.6). The kiosk polls the ICU status every 250 ms, ignores
  frames flagged as spoof, restarts when the tracked face changes, and keeps the median of 3 readings.
- `IcuEstimatedAgeThreshold` (20) is the estimate needed for an 18+ product; the same margin (+2) applies to other
  ages. `IcuMaxAttempts` (3) popup scans per visit; the proof of age is forgotten when the kiosk returns home.
- `IcuAddress` is the camera's IP (`"Simulator"` in development). HTTP port 8060 by default, `IcuUseHttps: true`
  for port 44345 (its self-signed certificate is accepted). `IcuUser` / `IcuPassword` default to the ICU's
  factory values; if they were changed, put them in `appsettings.local.json`, not in the repository:

```json
{ "Kiosk": { "AgeCheck": { "IcuLite": true, "IcuAddress": "<camera IP>", "IcuUser": "<user>", "IcuPassword": "<password>" } } }
```

## Pictures and home videos (media server / FTP)

The backoffice uploads files to the FTP server and writes their **names** in the database; the kiosk downloads
whatever it does not have yet.

- Connection: table `MediaServer` (one row, `Id = 1`): host, port, user, password (clear text, shared by the
  backoffice and the kiosk), `UseTls` (explicit FTPS), remote `ImageFolder` / `VideoFolder`. `IsEnabled = 0`
  stops downloads. See `db/media-server-setup.sql`.
- Pictures needed: `Products.ImagePaths`, `Categories.ImagePath`, `Menus.ImagePath`. Local folder:
  `Kiosk:Media:ImageFolder` (default `media/images`). Subfolders are allowed; names that would leave the folder
  (`..\`, absolute paths) are refused and logged.
- Videos: table `HomeVideos` (`FileName`, `IsEnabled`, `SortOrder`, `ShowFrom` / `ShowUntil` as a yearly period
  in MMdd, e.g. 1201 → 1231 for Christmas). Only enabled videos are downloaded; a video plays when it is enabled,
  in its period (if it has one) and present locally. Local folder: `Kiosk:HomeScreen:VideoFolder`.
  While `HomeVideos` is empty, every video file in the local folder plays (as before). `Kiosk:Features:HomeVideos`
  turns home videos off entirely.
- When: at start-up (in the background, the kiosk opens without waiting), then every `Kiosk:Media:SyncMinutes`
  (default 15; 0 = start-up only). Downloads go to `name.part` and are renamed when complete. Each run is logged
  (`Media: …` lines). A file already present locally is never downloaded again: to replace a picture, give it a
  new name.
- Pictures are also fetched on demand: each time the catalogue screen is drawn (order start, category tapped),
  the pictures it shows that are missing locally are downloaded right away and the tiles redrawn. A picture the
  server does not have is not asked again for 2 minutes.
- Catalogue changes need no restart: the catalogue is read again from the database when an order starts, when a
  category is tapped and when the manager screen opens; the screen is refreshed only if something changed.
  A new product shows to customers once it is loaded in a channel (products without stock are never shown).
