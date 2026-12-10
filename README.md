# Vending

Kiosk (WPF) and API for automatic shops based on Jofemar Vision ES-Plus V8 machines.

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the design, decisions and open questions, and [docs/CONFIGURATION.md](docs/CONFIGURATION.md) for the settings that replace `mach.ini`.

## Build & test

Requires the .NET 10 SDK.

```bash
dotnet test
```

The libraries are cross-platform, so the domain and driver tests run on any OS. The WPF kiosk only runs on Windows.

## Run the kiosk without hardware (Windows)

```bash
dotnet run --project src/Vending.Kiosk -- --simulator
```

- **What it uses:** a demo catalogue in a local SQLite file (`vending-demo.db`), with every device simulated.
- **Window:** the kiosk opens as a half-size portrait window, the 1080×1920 layout scaled down.
- **The "Simulateur" panel next to it lets you:**
  - insert coins, empty or refill the coin tubes;
  - choose what the next card does (approved, declined, cancelled, no answer);
  - jam a channel, mark it sold out, or make it lose its status;
  - take the products out of the hatch.

Without `--simulator`, `appsettings.json` is used: SQL Server, real JSD, Ingenico and so on. Put machine-specific values in `appsettings.local.json`, which overrides it.

## Use your own SQL Server

Create `appsettings.local.json` next to `Vending.Kiosk.exe`. It's git-ignored, so the password never reaches the repository:

```json
{
  "Database": {
    "Provider": "SqlServer",
    "ConnectionString": "Server=MYSERVER\\SQLEXPRESS;Database=MultiselfVending;User Id=vending;Password=…;TrustServerCertificate=True",
    "SeedDemoData": true
  }
}
```

On start-up the kiosk creates the database if it doesn't exist and applies the migrations. With `SeedDemoData` it also fills an empty database with the demo catalogue.

This file is read last, so it also works together with `--simulator`: real database, simulated devices.

The database login needs permission to create the database the first time, for example `dbcreator`; afterwards `db_owner` on that database is enough. To create the schema yourself instead, run [`db/create-or-update-database.sql`](db/create-or-update-database.sql), which is idempotent.

## Logs

Notable events go to text files next to the exe, one per month in a folder per year: `logs\2026\11_november.txt`. Every line starts with the date and time:

```
2026-11-30 12:04:51.207 [INF] Kiosk: Order started
2026-11-30 12:05:33.940 [INF] Kiosk: Card sale Completed: charged 4,20 €, refunded 0 € — Vos produits sont dans : Machine 1
```

That covers orders, sales, payment problems, doors, the manager screen and every stock change, temperature changes, and the JSD, terminal and coin-changer drivers. Levels are set in `appsettings.json` (`Logging:LogLevel`), and the folder can be changed with `Logging:File:Folder`.

## Pictures

- **Product and category pictures:** go in `media/images` next to the exe. The catalogue stores just the file name (`chips.png`).
- **Shop logo:** is `media/shop-logo.png`, shown 200×70 top-left.
- **Later:** the backoffice will upload them and kiosks will download them.
- **Artwork and font:** the interface artwork is in `src/Vending.Kiosk/Assets`. The font is Montserrat (SIL Open Font License, `Assets/Fonts/OFL.txt`).

## Vendor DLLs

Copy these into `lib/` (git-ignored) to build the real device drivers. Without them, everything else still builds.

- `CB.dll`: Ingenico (keep the name as delivered; namespace `Bleutec.CB`)
- `CF7000 API.dll` and `SiUSBXp.dll`: MEI coin changer, 32-bit, so the kiosk runs as x86

## Vendor material

Jofemar protocol PDFs and firmware are marked *Restricted*, so they are not stored in this repository. Keep them in a local `vendor-docs/` folder, which is git-ignored.
