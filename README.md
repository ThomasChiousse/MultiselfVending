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

## Vendor DLLs

Copy these into `lib/` (git-ignored) to build the real device drivers. Without them, everything else still builds.

- `Bleutec.CB.dll`: Ingenico
- `CF7000 API.dll` and `SiUSBXp.dll`: MEI coin changer, 32-bit, so the kiosk runs as x86

## Vendor material

Jofemar protocol PDFs and firmware are marked *Restricted*, so they are not stored in this repository. Keep them in a local `vendor-docs/` folder, which is git-ignored.
