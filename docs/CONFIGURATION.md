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
