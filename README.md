# Vending

Kiosk (WPF) and API for automatic shops based on Jofemar Vision ES-Plus V8 machines.

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the design, decisions and open questions.

## Build & test

Requires the .NET 10 SDK.

```bash
dotnet test
```

The libraries are cross-platform, so the domain and driver tests run on any OS. The WPF kiosk only runs on Windows.

## Vendor material

Jofemar protocol PDFs and firmware are marked *Restricted*, so they are not stored in this repository. Keep them in a local `vendor-docs/` folder, which is git-ignored.
