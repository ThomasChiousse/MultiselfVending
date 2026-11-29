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
| `[Hardware] COM-DOUCHETTE`, `DOUCHETTE-COM` | `QrScanner.Mode` / `QrScanner.Port` | `Serial` or `Keyboard` |
| `[Douchettes] Qwerty` | `QrScanner.ScannerIsQwerty` | |
| `[SPECIAL] TAILLECODEBARRE` | `QrScanner.ExpectedLength` | |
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
