# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A Linux desktop app (C#, .NET 10, Avalonia UI; targets Arch Linux / `linux-x64`) that reads and flashes BMW MS45.0 / MS45.1 engine ECUs (DMEs) over an INPA-compatible OBDII cable. It talks to the ECU via **EdiabasLib** and automatically fixes checksums and RSA-signs any data it flashes. Mistakes in flash addresses, offsets, or checksum/signature logic can brick a real car's ECU, so treat changes to those areas with extreme care.

## Build

- Solution: `MS45 Flasher.sln`, single SDK-style project `MS45 Flasher/MS45 Flasher.csproj` (Avalonia 11, `net10.0`, `RuntimeIdentifier` `linux-x64`). It was ported from .NET Framework 4.5.2 / WPF, so don't reintroduce Windows-only APIs (WPF, `System.Windows`, `kernel32` P/Invoke, `System.Deployment`).
- Build: `dotnet build "MS45 Flasher.sln" -c Release`; run: `dotnet run --project "MS45 Flasher"`. Output is in `MS45 Flasher/bin/<Config>/net10.0/linux-x64/`.
- `GenerateAssemblyInfo` is off; version and assembly metadata live in `Properties/AssemblyInfo.cs`.
- `System.Configuration.ConfigurationManager` and `System.IO.Ports` (used by EdiabasLib's serial OBD interface) come from NuGet packages.
- Requires `EdiabasLib.dll` (https://github.com/uholeschak/ediabaslib), committed at `lib/EdiabasLib.dll` (the only tracked file in `lib/` besides `lib/README.md`, its GPL source notice); override with `-p:EdiabasLibPath=...`. Upstream has no Linux target, so it is built from the `net10-linux` branch of the fork https://github.com/ALFTavares/ediabaslib (upstream `e628f64` + `build/ediabaslib-net10-linux.patch`; steps in README). When replacing the DLL, update the commit, SHA-256 and version in `lib/README.md`.
- Because EdiabasLib is a raw DLL reference, its NuGet dependencies (BouncyCastle.Cryptography, Newtonsoft.Json, InTheHand.Net.Bluetooth, System.IO.Ports) are listed directly in the csproj; keep their versions in step with EdiabasLib's.
- `Program.Main` must call `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)` before any `EdiabasNet` is created; EdiabasLib's static initialiser needs code page 1252 and throws otherwise.
- Unit tests: `dotnet test "MS45 Flasher.sln"` (xUnit, `MS45 Flasher.Tests/`; plan and progress in `TODO-unit-tests.md`). They cover checksums, signing, layout validation, match checks, packet building and the ident/load session logic. Golden tests read stock dumps from the gitignored `Resources/` folder (recreate with `python3 Resources/fetch_stock_roms.py`) and are skipped when missing. **All new resources go in `Resources/`, in a subfolder that says what they are.** Tests passing is **not** a substitute for hardware verification of flash, checksum and signing changes. There is no lint configuration.

## Docs

User documentation lives in `docs/` at the repo root, one Markdown page per topic, listed in `docs/README.md` (e.g. `docs/read-files.md` explains the files "Read DME" saves). Keep it in step with behaviour changes, and don't put real VINs or other identifying car data in it.

## Runtime configuration

`App.config` (shipped as `MS45 Flasher.dll.config`) `appSettings`, loaded into static fields on `Global`:
- `Port` (default `/dev/ttyUSB0`), `ecuPath` (default `~/Ediabas/Ecu`; a leading `~` is expanded in `Global.cs`; if it doesn't exist, `SgbdLocator` falls back to the nearest `ediabas/Ecu` folder above the working or app directory, i.e. the gitignored project copy), `defaultSGBD` (default `D_MOTOR.GRP`, which should resolve to `MS450DS0.prg`; `10MDS45.prg` is the alternative). Cable latency should be 1ms. `StartEdiabas` throws if the SGBD can't be resolved, so the real error is shown instead of a vague ident failure.

## Architecture

Logic that can be unit tested lives in small UI-free classes: `FlashSession.cs` (identified DME, loaded files, which buttons are allowed; `Global` forwards to one shared instance), `FlashProtocol.cs` (`FlashLayout` address/size constants, `FileRules`, erase/flash/read packet builders), `ImageChecks.cs` (is a file an MS45 image, and file-vs-DME match checks), `ChecksumReport.cs` (the checksum check on load, and Fix Checksums: it runs the `Checksums_Signatures` correction steps on a copy and compares each field; see `docs/checksums.md`) and `EdiabasResults.cs` (result parsing). Changing a value in `FlashLayout` is a flash-address change: `FlashProtocolTests` asserts every constant so it needs a deliberate test edit. The rest of the logic lives in three files:

- **`Global.cs`** – static shared state: config values, DME identity (`VIN`, `HW_Ref`, `SW_Ref`, `diagProtocol`), and the currently loaded files `openedFlash` (external flash / tune) and `openedMPC` (CPU-internal flash).
- **`MainWindow.axaml.cs`** – UI handlers plus all ECU communication. Each operation (`IdentDME`, `ReadDME`, `FlashDME_Data`, `Flashfull`) creates its own `EdiabasNet` via `StartEdiabas()`, runs blocking EDIABAS jobs inside `Task.Run`, and updates the UI through `Dispatcher.UIThread.Invoke`. File pickers and Yes/No prompts go through `Dialogs.cs` (Avalonia has no MessageBox; prompts are async and default to "No"). `SleepInhibitor.cs` holds a `systemd-inhibit` lock during reads/flashes. `LatencyTimer.cs` sets the cable's FTDI latency timer to 1 ms for each DME operation (applied in `RunGuarded`) and restores the old value afterwards, skipping the change while another process has the port open (another program on the same cable needs 16 ms); writing it needs `Resources/udev/99-ms45-flasher-latency.rules`. Helpers `ExecuteJob`, `GetResult_String/ByteArray`, `ReadMemory`, `EraseECU`, `FlashBlock`, `RequestSecurityAccess` wrap EDIABAS job calls (job names are German BMW job names, e.g. `FLASH_SIGNATUR_PRUEFEN`, `STEUERGERAETE_RESET`).
- **`Checksums_Signatures.cs`** – security-access seed/key response, parameter and program checksum correction (CRC32-based), and RSA/MD5 signing of the parameter block (`SignMS45Parameters`) and the program (`SignMS45Program`, which hashes segments from both external flash and MPC).

### Key flows and invariants

- **Ident**: reads VIN/HW ref/SW ref/programming status/diag protocol. HW ref `0044560` = MS45.0, `0044570` = MS45.1. Read/Load buttons only enable after a successful ident.
- **Diag protocol branching**: `Global.diagProtocol == "BMW-FAST"` changes the sequence (e.g. `normaler_datenverkehr` jobs, security access skipped on read); otherwise the code drops back to `diagnose_mode DEFAULT;PC9600` / `SET_PARAMETER ;9600` afterwards.
- **File sizes** (validated on load):
  - Tune/parameters: 0x1D000–0x20000 bytes (read from ROMX 0x40000–0x5CFFF; flashed to 0x2040000–0x205CFFF). If a full 1 MB flash is loaded for a tune flash, the slice at 0x40000 (length 0x1D000) is used.
  - Full external flash: exactly 0x100000 bytes (ROMX 0x00000–0xFFFFF).
  - MPC (internal): exactly 0x70000 bytes (LAR 0x00000–0x6FFFF).
- **Full program flash** erases/writes external flash from 0x2060000 (program region = file offset 0x60000, length 0x9FF40) plus the MPC, after `CorrectProgramChecksums` + `SignMS45Program`. A full flash must not proceed without both `openedFlash` and `openedMPC` loaded (see commit 47674d6).
- **Match checks** before flashing: tune SW ref at file offset 0x10 vs DME `SW_Ref`; program HW ref at 0x6031C vs DME `HW_Ref`; flash/MPC pairing compares numeric strings at flash 0x60310 and MPC 0x100 (must differ by exactly 500). Mismatches prompt the user rather than hard-blocking. Hard errors on load, with no prompt: not a `.bin`, not an MS45 image (`ImageChecks.ValidateEcuImage`), or the other variant (MS45.0 vs MS45.1) than the identified DME.
- **Checksum gate:** Flash Tune / Flash Program only enable when the loaded file's checksums validate (`FlashSession` runs `ChecksumReport.Validate` on load). Fix Checksums writes `<name>_fixed.bin` and loads it.
- **ROM test sum** (tune 0x240–0x7C7, 64-bit, seed 0x0123456789ABCDEF): its offset depends on the software version (`Checksums_Signatures.RomTestSumOffsets`, pinned by `RomTestSumTests`). Unknown versions are never written. Only Fix Checksums corrects it; the flash flows don't, by decision.
- Multi-byte values in the binaries are big-endian; the code reverses bytes before `BitConverter`. Address bases subtracted in checksum/signing code (`0xFFE40000`, `0xFFF40000`, `0xFFF00000`) map CPU addresses to file offsets.

## License

GPL v3.
