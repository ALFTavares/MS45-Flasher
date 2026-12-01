# Known bugs

Bugs found while checking the suspected issues in `TODO-unit-tests.md`. Tick a box (`[x]`) when the bug is fixed **and** the fix has been checked on real hardware, as CLAUDE.md requires for flash, checksum and signing code. The regression tests for each bug are listed in `TODO-unit-tests.md`, Phase 13.

Line numbers refer to the code as it was when this file was written (2026-11-02).

## Open bugs

1. [ ] **The tune checksum uses the wrong starting value when the checksum table has more than one segment.** Severity: high, if any real tune has more than one segment.
   - **Where:** `Checksums_Signatures.cs` `CorrectParameterChecksums` (line 46) and `ValidateParameterLayout` (line 233).
   - **What:** the segment count is read from 0x104, and segment *i* is stored at 0x108 + 8i (start) and 0x10C + 8i (end). The CRC starting value is always read from **0x110**. With one segment, 0x110 lies just past the table, so the layout is consistent. With two or more, 0x110 is segment 1's *start address*, so the starting value becomes that address. `ValidateParameterLayout` accepts 1 to 16 segments, so such a file gets through validation.
   - **Confirmed:** I ran the current code on a synthetic tune with 2 segments. The validator accepted it, the starting value used was `0xFFE41000` (segment 1's start), and moving segment 1's start by 4 bytes changed the checksum (`20666A2A` → `E0E32DF9`).
   - **Not confirmed:** whether any real MS45 tune has more than one checksum segment. If every stock tune has exactly one, the bug can't be triggered by a real file, but a corrupt or edited file could still trigger it.
   - **Impact:** the tune region is erased and then written with a checksum the DME probably won't accept, so the car likely won't start until it's reflashed with a good file.
   - **Suggested fix:** check the segment counts in stock tunes first. If they're all 1, make `ValidateParameterLayout` reject any count other than 1, so a bad file is rejected before anything is erased. If some have more than one, find out where the starting value really is and fix `CorrectParameterChecksums`.
   - **Checked against stock files (2026-11-02):** I scanned every tune image in https://github.com/pazi88/Siemens_ms45_RR-definitions (`Stock ROMs/`): 85 tune files plus the tune slice at 0x40000 of 19 full flashes, so 104 in total, covering MS45.0 and MS45.1. All of them have the same layout: checksum count **1**, segment `0xFFE40200–0xFFE5CFFF`, initial value `0xFFFFFFFF` at 0x110, and 2 signature segments. The table is therefore `[count][start][end][initial]`, so the current checksum code is right for real files and only multi-segment files are mishandled. On all 104, the current code reproduces the stored checksum and signature exactly. The same scan also reproduced both program checksums and the program signature on all 14 full-flash + MPC pairs it could match.
   - **Status: fixed in code (2026-11-02), not yet checked on hardware.** `ValidateParameterLayout` now rejects any checksum segment count other than 1 ("unsupported checksum segment count (N, expected 1)"), before anything is erased. `CorrectParameterChecksums` is unchanged. After the change, all 104 stock images still pass and the synthetic 2-segment tune is rejected.

2. [ ] **A file loaded for one DME stays loaded and flashable after you identify a different DME.** Severity: medium.
   - **Where:** `MainWindow.axaml.cs` `IdentDME` (line 114), `FlashDME_Data` (line 530), `Flashfull` (line 702).
   - **What:** the tune, program and pairing match checks (`VerifyParameterMatch`, `VerifyProgramMatch`, `VerifyFlashMPCMatch`) only run when a file is loaded. `IdentDME` replaces `Global.SW_Ref`, `HW_Ref`, `VIN` and `diagProtocol`, but it doesn't clear `Global.openedFlash`/`openedMPC` or disable `FlashDME`/`FlashProgram`. The flash routines don't repeat the checks either.
   - **Scenario:** identify DME A, load a tune that matches A, swap to DME B on the bench, identify B, then click Flash. A's tune is checksummed, signed and written to B with no mismatch warning.
   - **Confirmed:** by reading the code. No line resets the loaded files or the flash buttons on ident, and neither flash routine calls a `Verify*Match` method.
   - **Suggested fix:** in `IdentDME`, when the identity changes, clear the loaded files and disable both flash buttons, or repeat the match checks. Also repeat the match checks at the start of `FlashDME_Data` and `Flashfull`.
   - **Status: fixed in code (2026-11-02), not yet checked on hardware.**
     - When a load finishes, `Global.filesCheckedFor` records the identity (VIN|HW ref|SW ref) the files were checked against.
     - When `IdentDME` sees a different identity, it clears the loaded files and disables flashing, and the status line says so. Identifying the same DME again keeps the files and the button states.
     - `FlashDME_Data` and `Flashfull` refuse to start, before any EDIABAS job is sent, if the current identity doesn't match `filesCheckedFor`.

3. [ ] **A failed or partial re-ident leaves the buttons enabled with blank DME details, and a blank HW ref passes the program match check.** Severity: medium.
   - **Where:** `MainWindow.axaml.cs` `IdentDME` (lines 114–168) and `VerifyProgramMatch` (line 331).
   - **What:**
     - `IdentDME` writes `VIN`, `HW_Ref` and `SW_Ref` before it knows whether ident worked, and `GetResult_String` returns `""` when a job fails. Read, Load and Flash are only ever *enabled* by ident, never disabled. So after one successful ident, a later failed one (cable unplugged, ignition off, wrong SGBD) leaves everything enabled with blank values. When `DIAGNOSEPROTOKOLL_LESEN` fails, it also returns early and leaves the old values on screen.
     - `VerifyProgramMatch` uses `binref.Contains(hwref)`. Since `"anything".Contains("")` is `true`, a blank `HW_Ref` makes **every** program file match, and the HW-mismatch warning never appears. (`VerifyParameterMatch` uses the check the other way round, so a blank `SW_Ref` gives a mismatch and the warning still appears.)
   - **Confirmed:** by reading the code. `"x".Contains("")` returning true is standard .NET behaviour.
   - **Suggested fix:** at the start of `IdentDME`, clear the identity and disable Read, Load and Flash, and re-enable them only after a complete, supported ident. Make `VerifyProgramMatch` and `VerifyParameterMatch` return `false` for a null or blank reference.
   - **Status: fixed in code (2026-11-02), not yet checked on hardware.**
     - `IdentDME` now starts by clearing the identity and the on-screen fields and disabling every DME action.
     - It sets `Global` and re-enables the buttons only when `DIAGNOSEPROTOKOLL_LESEN` succeeds and the HW ref is a supported MS45.0/MS45.1.
     - A failed or unsupported ident also clears the loaded files and shows a status message (it used to return silently).
     - `VerifyProgramMatch` and `VerifyParameterMatch` return `false` for a null or blank reference. Checked against the built DLL: a blank HW ref used to match and now doesn't.
     - **Design decision:** a blank SW ref or VIN does *not* block ident, the same as before. A DME whose tune flash failed may not report a SW ref, and blocking it would prevent recovery. In that case the tune match check now warns, and the user can confirm the warning to flash anyway.

4. [ ] **Controls stay enabled while a read or flash is running, so a second click can disturb a flash in progress.** Severity: high (can interrupt a flash after the erase).
   - **Where:** `MainWindow.axaml.cs`. `ReadDME`, `FlashDME_Data` and `Flashfull` never disable any control. `RefreshButtons` only runs on ident and load. Each operation `await`s `Task.Run`, so the UI keeps handling clicks.
   - **What:** EdiabasLib keeps **one static `SerialPort`** for all `EdInterfaceObd` instances (`EdInterfaceObd.cs:119`). `InterfaceConnect` reuses it if it is already open (line ~1571). `EdInterfaceObd.Dispose` → `InterfaceDisconnect` **closes it** (line ~1639). Nothing calls `InterfaceLock`. While a flash is running:
     - **Identify DME** runs `IdentDME` synchronously, which sends its own jobs on the same port mid-flash. Then its `using` block disposes the instance and closes the port under the flash. The next `flash_schreiben` fails after the erase.
     - Clicking **Flash Tune / Flash Program / Read** again starts a second sequence on the same port, with the same result.
     - The **Full Binary** checkbox calls `ClearLoadedFiles()`, so `Global.openedMPC` becomes null. `Flashfull` reads `Global.openedMPC` only *after* the external program is written (line 629), so `FlashBlock` throws on null. The result is external program written, MPC not written, which is a mismatched pair.
     - **Load File 2** during a program flash replaces `Global.openedMPC`. The MPC that gets written is then not the one `SignMS45Program` hashed, so the signature check fails.
   - **Confirmed:** by reading MainWindow and the EdiabasLib source. Not reproduced on hardware.
   - **Suggested fix:** disable every DME control (Identify, Read, Load ×2, Flash ×2, Full Binary, Load SGBD) for the whole of each operation, and restore with `RefreshButtons()` in a `finally`. Also add a simple `busy` flag that every handler checks. In `Flashfull`, copy `Global.openedMPC` into a local at the start and use that copy for both signing and flashing.
   - **Status: fixed in code (2026-11-02), not yet checked on hardware.** `RunGuarded` now holds a `_busy` flag for every operation (ident, SGBD load, file loads, read, flash). While busy `RefreshButtons` disables every control, including Identify, Load SGBD and Full Binary, and a second start is refused. `Flashfull` works on private clones of the external and MPC images, and signs and writes the same MPC array. Ident now runs its jobs in `Task.Run`, so the window no longer freezes. Not unit-testable (UI); check on the bench that no button is clickable mid-flash.

5. [ ] **A failed read is saved as if it were a complete backup.** Severity: medium-high (people take this backup before flashing).
   - **Where:** `MainWindow.axaml.cs` `ReadMemory` (line 361) and `ReadDME` (lines 242–310).
   - **What:**
     - `ReadMemory` returns the bytes read so far when a `speicher_lesen_ascii` job fails. `ReadDME` never checks the length and offers the Save dialog anyway, with no error shown. In full mode it also goes on to read the MPC after the external read failed.
     - A short `DATEN` reply isn't detected either, so the rest of the dump would be silently shifted.
     - When security access fails (non-BMW-FAST), `ReadDME` sets "Security Access Denied" and carries on reading anyway.
     - Loading a truncated file is rejected by the length checks, so it can't be flashed. The danger is a user who keeps a broken "backup" and only finds out when they need it.
   - **Suggested fix:** have `ReadMemory` return null on any failed job, and check `MemoryRead.Length == chunk.Length` for every chunk. `ReadDME` should abort with a clear message when security access fails or the length isn't `end - start + 1`, and should save nothing in that case. Optionally, build the dump in a preallocated array instead of `Concat` per chunk, which is quadratic (≈4100 copies of up to 1 MB for a full read).
   - **Status: fixed in code (2026-11-02), not yet checked on hardware.** `ReadMemory` returns null if a job fails or a chunk is missing/the wrong size, and fills a preallocated array (no more quadratic `Concat`). `ReadDME` stops with "Security Access Denied -- nothing was read" and saves nothing on any failed read; in full mode it doesn't read the MPC after a failed external read.

6. [ ] **Flash Tune with "Full Binary" ticked writes the tune slice without the tune-vs-DME check.** Severity: medium.
   - **Where:** `FlashSession.LoadFlashFile` (lines 186–210) and `FileRules.SelectTuneImage`.
   - **What:** with `fullBin == true`, a load only runs `VerifyProgramMatch` (HW ref at 0x6031C) and the flash/MPC pairing check. `VerifyParameterMatch` (SW ref at 0x40010) never runs. Once the MPC is loaded, `CanFlashTune` becomes true. Flash Tune then writes the 0x40000 slice onto whatever program is already in the DME. Loading a tune on its own warns about exactly this mismatch, but a full binary doesn't.
   - **Suggested fix:** in the full-binary path, also check `VerifyParameterMatch(file[0x40000..], SwRef)` and warn, or enable Flash Tune only after that check passes.
   - **Status: fixed in code (2026-11-02), not yet checked on hardware.** `LoadFlashFile` now runs `VerifyParameterMatch` on the 0x40000 slice for a full binary and asks the same tune-mismatch question. Tests: `FullBinaryWithATuneForAnotherDme_*`.

7. [ ] **Ident right after a flash replaces the flash result with "Identification failed".** Severity: medium (misleading at the worst moment). This is a regression from the bug 3 fix.
   - **Where:** `FlashDME_Data` line 544 and `Flashfull` line 719 call `IdentDME()` straight after `STEUERGERAETE_RESET`, or after a failed `FlashBlock`.
   - **What:** a DME that is rebooting, or stuck in boot mode after a failed write, probably won't answer `aif_lesen`/`DIAGNOSEPROTOKOLL_LESEN`. `IdentDME` now calls `SetStatus("Identification failed ...")`, which overwrites "Flash successful" or "Flash failed at 0x…". It also clears the loaded files, so a retry means loading them again. A user who sees "Identification failed" after a good flash may flash again for no reason. A user who loses the "Flash failed at 0x…" text loses the only diagnosis.
   - **Not confirmed:** whether the DME answers ident this soon after a reset. Check on hardware.
   - **Suggested fix:** after a flash, wait a few seconds before re-identifying, and on failure *append* to the flash status ("Flash successful — re-ident failed, identify again in a few seconds") rather than replacing it.
   - **Status: fixed in code (2026-11-02), not yet checked on hardware.** `IdentDME(flashResult)` waits 5 s, identifies, and if that fails (incomplete ident or unsupported/blank HW ref) waits another 5 s and retries, 3 attempts in all (the status line shows the attempt number), and keeps the flash result text on screen (ident problems are appended to it, not substituted). `Flashfull` also re-identifies and reports after a failed external write. Check on hardware that up to 15 s is long enough.

8. [ ] **`ValidateProgramLayout` accepts external segments outside the region that actually gets written.** Severity: low (only a crafted or corrupt file, but this is exactly what the validator exists to stop).
   - **Where:** `Checksums_Signatures.cs` `ValidateProgramLayout` (lines 276–307).
   - **What:** only 0x60000–0xFFF3F of the external file is flashed. Checksum and signature segments are only checked against the 1 MB file size. A segment that covers 0x00000–0x5FFFF (boot/tune) or 0xFFF40–0xFFFFF is hashed from the *file*, but the DME checks it against *its own* contents. The signature or checksum then fails, after the erase. In the same way, nothing checks that a checksum range excludes bytes that are written after it is computed (signature 0x60074–0x600B3, checksum words 0x60000/0x60340).
   - **Stock layout (all 19 full flashes in `Resources/StockROMs`):** checksums `0x0–0x6FFFF` (MPC) and `0xFFF60608–0xFFFFFF3F`. Signature `0x0+0x70000`, `0xFFF60000+0x70`, `0xFFF60100+0x9FE40`. All of it lies inside the written region, so tightening the validator to `[0xFFF60000, 0xFFFFFF3F]` doesn't reject any stock file. The tune equivalent (`ValidateParameterLayout`) already bounds segments by the flashed length.
   - **Suggested fix:** bound external ranges by `ProgramOffsetInFile .. ProgramOffsetInFile + ProgramLength - 1`, and reject checksum ranges that overlap 0x60074–0x600B3.
   - **Status: fixed in code (2026-11-02), not yet checked on hardware.** External checksum and signature ranges must lie inside 0x60000..0xFFF3F, signature ranges can't cover 0x60074..0x600B3, and checksum ranges can't cover 0x60000..0x600B3 or 0x60340..0x60343. A golden test validates every matching stock full-flash/MPC pair and all pass.

9. [ ] **Smaller items.** Severity: low.
   - Flashing the program never checks that the tune **already in the DME** suits the new program. Only the program's HW ref is checked. Worth a warning if the DME's `SW_Ref` doesn't match the tune slice at 0x40010 of the loaded full binary.
   - `SleepInhibitor` is held only inside `ReadMemory`/`FlashBlock`, not across the erase, the gaps between blocks or the post-flash checks. If it can't be acquired (no `systemd-inhibit`, polkit refusal) it only writes a `Debug` line, so the user is never told.
   - After a failed erase/flash on a K-line (non-BMW-FAST) DME, the session is left at 115200 baud in programming mode. Nothing resets it to `DEFAULT;PC9600`, so the next ident may fail until the ignition is cycled.
   - BMW-FAST post-flash differs between the two flashes: `FlashDME_Data` sends `diagnose_mode DEFAULT` before `normaler_datenverkehr ja;nein;ja`, but `Flashfull` doesn't. This was already in the original code, so it may be deliberate. Confirm against WinKFP.
   - `IdentDME` runs blocking EDIABAS jobs on the UI thread, so the window freezes during every ident, including the one after each flash.
   - **Status (2026-11-02), not yet checked on hardware:**
     - Program-vs-DME tune: covered by the bug 6 fix (a full binary's tune is checked at load).
     - Sleep inhibitor: now held for the whole read/flash (erase and post-flash checks included). `Acquire` detects an immediate refusal, and a flash asks "Continue anyway?" if the lock couldn't be taken (a read just goes ahead).
     - K-line DME left in programming mode: after a failed security access, erase, flash or post-flash step (and after every read) the app now sends `diagnose_mode DEFAULT;PC9600` and `SET_PARAMETER ;9600` best effort. **This is new traffic on failure paths; check on the bench.** (The host serial port itself is closed and reopened per operation.)
     - UI freeze during ident: fixed (see bug 4).
     - BMW-FAST post-flash difference: **left as is**, since it's original behaviour and may be deliberate. Compare against a WinKFP trace before changing it.

## Checked, not bugs

These were flagged as possible bugs in `TODO-unit-tests.md`. After checking, none of them can be triggered by the current code. The related tests stay in the plan as guards.

- **Address `0xFFF00000` takes the MPC branch in `CorrectProgramChecksums` (test item 21).** The checksum code and `ValidateProgramLayout` handle this boundary differently from `SignMS45Program`, but the validator rejects a checksum range starting at `0xFFF00000` (checked: "program checksum range at 0x60008 out of range"). `Flashfull` always validates first, so the rejection fails safe: nothing is erased. The only side effect is that the checksum range can never start at external-flash offset 0, which stock files don't do.
- **`CorrectProgramChecksums` and `SignMS45Program` modify `Global.openedFlash` in place (item 24).** Confirmed: both return the input array. But running them again (for example, retrying after a failed flash) gives byte-identical output (checked), and the tune path takes copies (`Skip/Take/ToArray`, `ToArray`). This is a design wart, not a bug.
- **`VerifyParameterMatch` crashes when `SW_Ref` is null (item 59).** It can't happen. `GetResult_String` returns `""`, never `null`, and Load is only enabled after ident has set `SW_Ref`. The real problem with a blank SW/HW ref is bug 3.
- **The `FlashBlock` progress calculation divides by zero for a 1-byte block (item 72).** The formula really does throw `DivideByZeroException` when `blockEnd == blockStart` (checked). But `FlashBlock` is only called with the fixed ranges 0x2040000–0x205CFFF, 0x2060000–0x20FFF3F and 0–0x6FFFF, so this can't happen. Guard against it if those ranges are ever made configurable.
- **`GetResult_ByteArray` crashes when `OpData` is null (item 76).** EdiabasLib's job results always carry a value, so I found no way to trigger it. Callers also don't check for a `null` *return* (missing result) in `RequestSecurityAccess` and `ReadMemory`. But `ExecuteJob` has already required `JOB_STATUS == OKAY`, any exception is caught by `RunGuarded`, and security access happens before any erase. The worst case is an unhelpful error message.
