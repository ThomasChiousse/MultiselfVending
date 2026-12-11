# Architecture

Kiosk software for automatic shops built on Jofemar Vision ES-Plus V8 machines, plus the API used by the web backoffice.

## Vocabulary

| Term | Meaning |
|---|---|
| **Shop** | One automatic shop at one address. A backoffice user can manage several shops. |
| **Payment module** | The PC with the 1080×1920 touchscreen. Runs the kiosk app **and its own SQL Server**. Usually one per shop. |
| **Dispensing module** | One ES-Plus V8. A JSD drives 1 to 4 of them (machine numbers 0–3), over RS232 from the payment module. |
| **Channel** | One spiral: machine 0–3 · tray 11 (bottom)–18 (top) · channel 0–9. Written `m.t.c`. |

## Topology

```
                   ┌───────────────────────────── Internet ─────────────────────────────┐
  Web backoffice ──┤ HTTPS REST                                                          │
                   │            Vending.Api  (ASP.NET Core, central SQL Server)          │
                   │              ▲  SignalR hub (outbound from each kiosk)              │
                   └──────────────┼──────────────────────────────────────────────────────┘
                                  │  catalogue/config down · sales/stock/alerts up · remote commands
   Payment module (Win10 / Win10 IoT)
   ┌──────────────────────────────┴──────────────────────────────────────┐
   │ Vending.Kiosk (WPF, .NET 10)                                         │
   │   local SQL Server: full copy of this shop's catalogue, stock, sales │
   │   outbox → sync to API when online; works fully offline              │
   ├───────────┬──────────────┬──────────────┬───────────┬───────────────┤
   │ COM: JSD  │ COM/TCP: TPE │ USB: CF7000  │ USB: Pico │ LAN: ICU Lite │
   └───────────┴──────────────┴──────────────┴───────────┴───────────────┘
```

- **Each payment module keeps selling when the Internet is down.** Its local database is the source of truth for what is physically in its machines.
- **The kiosk only makes outbound connections.** It opens a SignalR connection to the API. Backoffice actions (eject a product, give back coins, push a new catalogue, upload a video) reach it through that connection. No inbound port is opened on shop networks, and nothing polls a `DEMANDE_*` table.
- **Customer accounts.** The kiosk never connects to the general customer SQL Server. A first-time QR login asks the API, which looks the customer up centrally and returns the profile plus that shop's credit. The kiosk then caches the customer locally. This removes a database connection string from every kiosk in the field.
- **Ownership of data.** Catalogue, prices, menus, happy hours and videos are edited in the backoffice and pushed down. Sales, stock movements, faults and temperatures are produced by the kiosk and pushed up. Stock is the one thing edited on both sides: refills on site, ejections from the backoffice. It is stored as an append-only movement log, so syncing is a merge, not a conflict.

## Solution layout

```
src/
  Vending.Domain                 business rules only, no I/O                         ✅
  Vending.Hardware.Abstractions  device interfaces, serial transport                 ✅
  Vending.Hardware.Jofemar       J-Connect RS232 link + Vision 402 client            ✅
  Vending.Hardware.Payment.Pax   PAX IM30 through the MPAv6 TCP bridge                ✅
  Vending.Hardware.Payment.Ingenico  Ingenico through the vendor DLL (lib/)           🟡 adapter tested, DLL shim to compile on Windows
  Vending.Hardware.CoinChanger.Cf7000  MEI CF7000 through MEI's USB API (lib/)        🟡 compiled against the DLL, untested on hardware
  Vending.Hardware.Pico          Pico 2 GPIO client + firmware v2 (firmware/main.py)  ✅
  Vending.Hardware.AgeCheck      ICU Lite (REST on LAN), Multi24sur7 QR              ⏳
  Vending.Hardware.Printing      USB receipt printer (model to identify)              ⏳
  Vending.Hardware.Simulators    fakes for every device, selectable in config        ✅
  Vending.Application            cash session, card sale, dispense orchestrator, crash recovery, configuration ✅; sync, monitors ⏳
  Vending.Persistence            EF Core + SQL Server: model, migration, stores, sale journal, customer accounts ✅
  Vending.Integration.Smocli     central customer database (SMOCLI): token/GetMag API + SQL (accounts, CREDIT) 🟡 untested against the real server
  Vending.Contracts              DTOs shared by API ⇄ kiosk ⇄ backoffice              ⏳
  Vending.Kiosk.Core             screen logic (view models), localization, composition — no WPF, tested headless ✅
  Vending.Kiosk                  WPF views, 1080×1920, simulator panel               🟡 builds; not yet run on Windows
  Vending.Api                    ASP.NET Core REST + SignalR                          ⏳
tests/                           one test project per src project
```

## Key decisions

### Target: .NET 10 LTS
.NET 11 is a short-term release and support for both ends around the same date (late 2028). .NET 10 has a mature ecosystem. The next move is .NET 12 LTS. **To check:** the exact Win10 IoT builds in the field. LTSC 2019/2021 are fine; anything older needs verifying.

### Vendor DLLs and x86
- **Where they live:** `lib/`, git-ignored. That's the Ingenico `CB.dll`, MEI's `CF7000 API.dll`, and Silicon Labs' native `SiUSBXp.dll`.
- **Ingenico licence `bleutec.txt`:** CB.dll asks the TPE for its number at start-up and compares a hash of it with `bleutec.txt` next to the exe. It's one file per TPE, generated by hand and placed next to the exe on each kiosk (never in the repository). If it's missing, the kiosk logs an error at start-up and shows a message. If it's made for another TPE, the DLL silently ignores every request: the kiosk logs `fin_initialisation = False` and card payment is unavailable.
- **CB.dll needs NLS globalization:** the DLL finds its frame markers (STX, DLE ETX) with culture-sensitive `IndexOf`. Under ICU (the .NET 5+ default), control characters are ignored, so the DLL never recognises the TPE's answers. The kiosk therefore runs with `System.Globalization.UseNls=true` (set in `Vending.Kiosk.csproj`).
- **Builds without them:** each adapter compiles its DLL-facing file only when the DLL is present, so CI builds everything else.
- **x86:** MEI's API is a .NET 2.0 assembly that P/Invokes the 32-bit `SiUSBXp.dll`, so **the kiosk process runs as x86**. Memory needs are small, so this is harmless. If the Ingenico DLL turns out to be 64-bit only, we'd move one of them to a small helper process.

### Feature switches
Each payment module has a configuration profile, edited in the backoffice and cached locally: which payment means, coin changer, age check (ICU / QR), microwave, laundry, menus, recommendations, videos... At start-up the host only **registers the modules that are enabled**. A disabled feature has no code running and no `if (gpioActive)` checks scattered through the screens. Hardware ports and addresses also live in this profile, replacing `mach.ini`.

### Languages
- **Interface text:** one resource file per language, French by default, switched live from the screen. Adding a language does not touch code.
- **Catalogue text** (product, category, menu, step names and descriptions): stored per language in the database (`LocalizedText`), falling back to French.

### Database
- **Engine:** SQL Server locally on each payment module, with EF Core 10 and migrations in `Vending.Persistence/Migrations`. Tests run the same model on in-memory SQLite.
- **Separate persistence model:** the persistence entities are distinct from the domain, and the stores map between the two. That keeps EF out of business rules and lets the backoffice schema evolve on its own.
- **Catalogue texts:** stored as one JSON column per text, keyed by culture.
- **Stock:** one row per batch with its position in the channel. Every change is also appended to `StockMovements`, which is what gets synced to the API.
- **Sales:** `SaleUnits` holds one row per physical unit with its share of the price and its VAT rate, as the basis for accounting and refunds.

### Money and VAT
- `decimal` euros, rounded to the cent half away from zero.
- **Product prices:** each product stores a buying price excluding VAT (margin reports only), a selling price including VAT, and a reference to a VAT rate. Rates are a table, so a rate change is one update.
- **Menus mixing VAT rates:** the menu price is spread over its components in proportion to their normal prices, and each supplement goes to its own product (`VatBreakdown`).
- **Every sale line stores a snapshot** of the price paid, the rate and the reason (regular / discount / happy hour).

### Pricing rules (`Vending.Domain.Pricing`)
- A product discount can be flat or %.
- A happy hour applies a % to chosen products, on chosen weekdays and in a time slot. Slots can run past midnight and have an optional validity period.
- **Discount and happy hour do not stack:** the customer gets the lower price. ⚠️ To confirm.
- The price is fixed when the item goes into the cart.

### Stock: several products in one channel (`Vending.Domain.Stock`)
A channel holds an **ordered list of batches** (product, quantity, expiry), front first. For example: 3× p1 then 6× p2 behind.
- **What can be sold:** only the front unit. An **expired front unit blocks the channel** and is flagged for ejection from the backoffice.
- **Catalogue counts** only include units reachable without buying anything else.
- **Dispense planning** (`DispensePlanner`) simulates the order on a copy of the stock:
  - buying the p1 in front makes the p2 behind it reachable in the same order;
  - it prefers the channel whose front expires first;
  - units from the same channel keep their physical order;
  - heavy/fragile products go first;
  - it reports what cannot be served *before* the customer pays.

### Menus (`Vending.Domain.Menus`)
- A menu has a base price and a list of steps (starter, main, dessert, drink...).
- Each step has a min/max number of choices (min 0 makes it optional) and a list of options.
- Each option is a product with an optional supplement (Red Bull +0.50 €).

### Recommendations
1. Products associated with the products in the cart (0–3 per product).
2. Then the global recommendations.
3. Never anything already in the cart, inactive or out of stock.
4. An empty list means no popup.

### Recredit
- Each product can carry a recredit amount per unit.
- It is credited to the customer's account only if they were logged in when buying.
- Only products bought on their own earn it. ⚠️ To confirm for menu components.

### Payment flow (card)
1. Pre-authorisation of the cart total.
2. Dispense.
3. **Capture of the amount actually dispensed** (the "enregistrement").

The sale is written to the local DB before step 2, with its state updated after each product. If the app crashes mid-sale, it resumes on restart: it asks the JSD for the token states (op. 155 with the token only), then captures or releases. A customer is never charged for something that did not fall.

Cash (CF7000) follows the same rule (`CashPaymentSession`):
- Change and refunds are computed from what was actually dispensed.
- **Anything the tubes cannot pay back is reported as owed.** It is credited to the customer's account, or logged so the backoffice can dispense it later. Nothing is kept silently.
- The old code never gave change on overpayment: its `DispenseChange` call was commented out.

### JSD driver (`Vending.Hardware.Jofemar`)
Rebuilt from Jofemar's specs (SP208M10N000EN rev.4, SP208M10N001EN rev.9) and checked against their simulator source:
- `JConnectLink` handles framing, escaping and CRC16/0x8005. It keeps **one frame in flight**, with 500 ms ACK timeout, 3 attempts, NACK → resend, and NACK on corrupt input.
- **Duplicate suppression:** a resent JSD frame is ACKed again but not processed twice. The old code processed it twice.
- **Serial reads** use `BaseStream.ReadAsync` instead of the `DataReceived` event.
- `VisionClient` sends typed commands (op. 155 with heavy flag and elevator settings, etc.) and raises typed events (`DispenseStatusReport`, `MachineStatusReport`...).
- **Fixed from the old code:** the licensing application number is 600 = `0x258`, not `0x256`.
- **`JofemarDispenser`** (`IDispenser`) runs one unit through op. 155 and follows its 204 statuses:
  - **Delivered:** collected (3), or fell but not collected in time (10).
  - **Retried on the same channel with a new token:** queue full (6) or removed from the queue (12).
  - **Channel out of service:** fault, not connected, expired, or sold out. Sold out also sends op. 108 (reset sold-out flags).
  - **Unknown:** no final status, or the JSD lost the token.

### Dispensing a sale (`Vending.Application`)
- **`DispenseOrchestrator`** runs the plan:
  - up to N requests in flight, so one elevator trip carries several products;
  - requests sent heavy-first;
  - a unit waits until the one in front of it in the same channel has left;
  - stock is decremented as soon as a unit leaves its channel, even if it's never collected.
- **When a channel fails:** it is blocked, the units behind it are skipped, and what's missing is re-planned on other channels (up to 3 rounds).
- **Unknown results are never retried, to avoid a double dispense:** if the unit was seen leaving its channel it counts as delivered, otherwise as not delivered. Either way it's flagged for the backoffice.
- **Journal:** `EfSaleJournal` saves every step before the call returns:
  - the sale, its lines and its per-unit shares;
  - the pre-authorisation reference;
  - each attempt (token, left channel, result).
  "Left channel" decrements the stock batch and writes a `StockMovement` in the same transaction.
- **Crash recovery:** `SaleRecovery` runs at start-up, before the kiosk takes customers.
  - A sale interrupted before payment is closed as abandoned.
  - An authorised card sale is captured for exactly the units recorded as fallen (0 € = release).
  - Cash and account sales record what is owed, for the backoffice.
- **`CardSaleProcessor`:**
  1. Checks availability *before* touching the terminal.
  2. Pre-authorises the total.
  3. Dispenses.
  4. Captures `total − refund` (0 € = release). The refund (`UnitShares.RefundFor`) is the exact value of the undelivered units, menu shares included.
  
  A failed capture is reported for follow-up.
- **Confirmed rules:**
  - **A unit that fell but wasn't collected in time is charged.** Otherwise a customer could leave dispensed items in the hatch on purpose and get them for free.
  - **The most expensive share is refunded first.** When a product is both alone and inside a menu and one unit fails, the customer gets the higher of the two shares back.

### Manager screen
- **Access:** opening a machine door (JSD op 201, which the JSD sends unprompted) opens the manager screen on that machine. The door key is the credential.
- **Never during a sale:** if a customer is paying or products are falling, it opens as soon as that sale is over, provided the door is still open.
- **Layout:** one machine at a time (‹ › to switch). Trays run 18 (top) to 11 (bottom), channels left to right. The colour shows each channel's state:
  - red: an expired unit in front;
  - orange: a date is close;
  - dark grey: blocked;
  - light grey: empty.

  The door state and temperature (current, setpoint, apply when the door is closed) are shown at the top.
- **Channel editor:**
  - content from front to back;
  - quantity and best-before date per batch;
  - add a product behind, with an A–Z picker;
  - empty or unblock the channel;
  - dispense one unit to test.

  Every change is saved immediately with a stock movement (refill, correction, or ejection for test dispenses), so test dispenses never count as sales.
- **Auto-exit:** the screen closes after 4 minutes without a touch (`ManagerInactivitySeconds`). A forgotten manager screen used to let customers dispense for free.

### Remote commands
- **Commands:** eject from a channel, dispense coins, reload the catalogue, restart, light on/off.
- **Delivery:** the API queues them and pushes them over SignalR.
- **When they run:** **only while the kiosk is idle on the home screen**. If a customer is mid-order, the command waits. While a command runs, the home screen shows a short "maintenance" overlay.
- **Idempotency:** each command has an id, so a reconnect never runs it twice. The result goes back to the API.

### Home-screen videos
- **Upload:** in the backoffice, stored by the API.
- **Download:** each kiosk downloads the files assigned to it in the background, checked by hash.
- **Playback:** the playlist, order and time windows are defined in the backoffice.
- No more copying files by hand.

### Pico 2 (microwave, laundry)
- **Protocol:** one text command per line over USB serial at 115200 baud. `PicoGpioBoard` supports both firmware versions and detects which one it's talking to.
- **Firmware v2** (`src/Vending.Hardware.Pico/firmware/main.py`):
  - Its replies match v1, so the current software keeps working with it.
  - Reads inputs without driving the pin. v1's `GET_VALUE_IN` drives the pin low for 1 s before reading, which can short an input the machine drives high and blocks the board.
  - Times relay pulses on the board (`PULSE_<pin>_<ms>`), so a microwave relay is released even if the kiosk crashes.

### Receipts
- **Printer:** USB thermal printer (APS), printed through its Windows print queue ("Thermal Receipt Printer"), so any model works.
- **Paper status:** reading paper-low or paper-out needs the exact model (ESC/POS status commands). That's for later.
- **Receipt content:** shop header, lines, VAT breakdown, and the card receipt returned by the terminal.

## Open questions

1. **Discounts:** should a product discount and a happy hour stack, or does the customer get the best of the two (current choice)?
2. **Menu components:** do recredit and recommendations apply to them, or only to products bought on their own?
3. **Pico firmware v2:** can it be deployed? See the Pico section above.
