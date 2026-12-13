# Unit test plan

Plan for adding unit tests to MS45 Flasher. Tick a box (`[x]`) when the test is written and passing.

The tests focus on code that can run without a car: checksum correction, RSA signing, file/layout validation, match checks, and how EDIABAS request packets are built. A bug in any of these can brick an ECU, so they come first. Anything that needs a real DME still has to be checked on hardware.

## Approach

- **Framework:** xUnit, in a new project `MS45 Flasher.Tests/` (`net10.0`), added to `MS45 Flasher.sln`. Run with `dotnet test "MS45 Flasher.sln"`.
- **Access to code under test:** `Checksums_Signatures` is `internal`, and `Crc32`, `GetChecksum`, `Append0`, `ToFixedLength64`, the `Verify*Match` methods and the packet-building code are `private`. Add `[assembly: InternalsVisibleTo("MS45 Flasher.Tests")]` to `Properties/AssemblyInfo.cs` and make the helpers you need `internal`. Don't change their logic.
- **Golden test data:** stock BMW dumps (tune, full 1 MB flash, MPC) can't be committed. Put them in a gitignored `Resources/` folder at the repository root (see `Resources/README.md`; `python3 Resources/fetch_stock_roms.py` recreates the pazi88 dumps). Tests that need them should be **skipped, not failed**, when the files are missing, and the skip message should say which file is missing. Everything else uses small synthetic images built in code.
- **Characterisation first:** where nothing exists to check the expected output against, capture the current output once (after checking it on hardware or against a stock file) and assert that it never changes. These tests guard against regressions; they don't prove the code is correct.
- **Don't fix bugs inside a test PR.** If a test turns up a suspected bug, mark it with a skip reason, open an issue, and fix it separately with the hardware check that CLAUDE.md requires.

## Phase 0: Infrastructure

1. [x] Create the `MS45 Flasher.Tests` xUnit project, reference `MS45 Flasher.csproj`, add it to the solution, and confirm `dotnet test` runs an empty test.
2. [x] Add `InternalsVisibleTo("MS45 Flasher.Tests")` and make the required private helpers `internal`. Confirm the app still builds and nothing else changes.
3. [x] Add a gitignored `Resources/` directory, a `TestData.TryLoad(name)` helper that skips the test when the file is missing, and a README note listing the expected file names (e.g. `stock_tune.bin`, `stock_flash.bin`, `stock_mpc.bin`). Source: `Stock ROMs/` in https://github.com/pazi88/Siemens_ms45_RR-definitions (85 tunes, 19 full flashes and 4 MPC images, MS45.0 and MS45.1). **Done differently:** `Resources/fetch_stock_roms.py` downloads and sorts them into `Resources/StockROMs/<MS45.0|MS45.1>/<tunes|full-flash|mpc>/`, and the dumps stay out of git. Paths are relative to `Resources/`, e.g. `Own/tunes/stock_tune.bin`.
4. [x] Add a `SyntheticImage` builder that makes zero-filled tune (0x1D000), external flash (0x100000) and MPC (0x70000) buffers, with helpers to write big-endian `uint`s and to fill in valid checksum and signature segment tables.
5. [x] Decide how to handle `EdiabasLib.dll` in CI: either build it in CI, or move the pure logic into a small library with no Avalonia or EdiabasLib dependency so the tests build without it. Write down the decision in this file.

    **Decision (2026-11-02):** build `EdiabasLib.dll` in CI; don't split out a dependency-free library.
    - The tests reference the app project, which needs `lib/EdiabasLib.dll`. No CI exists yet. When one is added it should clone ediabaslib at commit `e628f64`, apply `build/ediabaslib-net10-linux.patch`, build with `-p:TargetFrameworks=net10.0` (README steps), copy the DLL to `lib/`, then run `dotnet test "MS45 Flasher.sln"`. Cache the built DLL keyed on the patch hash and commit.
    - Why not a split library: items 75-76 need `EdiabasNet.ResultData` from EdiabasLib anyway, and a new project would move checksum/signing code that can brick an ECU, for little gain. Phases 9-11 still extract pure helpers into static classes inside the app project.
    - Tests never open a window or touch Avalonia at runtime, so no display is needed on the CI runner.
    - Locally, `dotnet test` works as soon as `lib/EdiabasLib.dll` exists (or pass `-p:EdiabasLibPath=...`).

## Phase 1: CRC32 (`Checksums_Signatures.Crc32`)

6. [x] An empty buffer returns the initial value unchanged.
7. [x] Known vector: `"123456789"` with initial `0xFFFFFFFF` gives the CRC-32/MPEG-2 check value `0x0376E6E7` (non-reflected, polynomial 0x04C11DB7, no final XOR, which is what the table implements).
8. [x] The initial value is honoured: different initial values give different results, and `Crc32(a ++ b, init) == Crc32(b, Crc32(a, init))`. Program checksums rely on this chaining property.
9. [x] Table sanity check: entry `[1] == 0x04C11DB7`, and every entry matches the bitwise CRC calculation for its index.

## Phase 2: Parameter checksum (`CorrectParameterChecksums` / `GetChecksum`)

10. [x] **Golden:** a stock tune that is already correct comes back byte-for-byte identical after `CorrectParameterChecksums`.
11. [x] **Golden:** change one byte inside a checksummed segment of a stock tune. The checksum at 0x100–0x103 changes, and correcting a second time gives the same result (the function is idempotent).
12. [x] Synthetic: with one segment, the value written to 0x100 (big-endian) equals `Crc32(bin[start-0xFFE40000 .. end-0xFFE40000], initial@0x110)`.
13. [x] Synthetic: with several segments, the CRC chains across them in table order.
14. [x] Only bytes 0x100–0x103 change; every other byte of the buffer stays the same.
15. [ ] With more than one segment, the initial value is read from 0x110, which is also where the segment table puts segment 1's start address. **Confirmed bug, see `TODO-bugs.md` #1.** The regression tests are items 80–82.

## Phase 3: Program checksums (`CorrectProgramChecksums`)

16. [x] **Golden:** a stock flash + MPC pair is unchanged after correction (checksum 1 at 0x60000 and checksum 2 at 0x60340).
17. [x] Synthetic: both segments in external flash (address > 0xFFF00000) are mapped to file offsets with `- 0xFFF00000`.
18. [x] Synthetic: both segments in MPC (address ≤ 0xFFF00000) are read from the `mpc` buffer at the raw address.
19. [x] Synthetic: a mixed case, with segment 1 in the MPC and segment 2 in external flash, chains the CRC correctly.
20. [x] The end address is inclusive: the byte at `end` affects the checksum, and the byte at `end + 1` doesn't.
21. [x] Boundary: a checksum range starting at exactly `0xFFF00000` is rejected by `ValidateProgramLayout`, so `CorrectProgramChecksums` never sees it. A signature segment starting at `0xFFF00000` is accepted and hashed from external offset 0. Assert both. (Checked, not a bug: see `TODO-bugs.md`.)
22. [x] Checksum 2 uses its own table (0x60348–0x60358) and writes to 0x60340. With stock ranges it equals checksum 1.
23. [x] Only 0x60000–0x60003 and 0x60340–0x60343 change in `external`, and `mpc` isn't modified at all.
24. [x] Assert that `CorrectProgramChecksums` and `SignMS45Program` **modify their input in place** (they return the same array), and that running correct-then-sign a second time gives byte-identical output. A retry in `Flashfull` relies on this. (Checked, not a bug.)

## Phase 4: RSA helpers (`Append0`, `ToFixedLength64`)

25. [x] `Append0` returns the input with one trailing `0x00`, so a hash with its top bit set (e.g. all `0xFF`) still becomes a positive `BigInteger`.
26. [x] `ToFixedLength64` returns exactly 64 bytes for a value that needs 64 bytes plus a sign byte (top bit set, so `ToByteArray` gives 65 bytes).
27. [x] `ToFixedLength64` zero-pads a small value (e.g. `BigInteger.One` → `01 00 … 00`) to 64 bytes. This guards the previous out-of-range bug.
28. [x] `ToFixedLength64(0)` returns 64 zero bytes.

## Phase 5: Parameter signature (`SignMS45Parameters`)

29. [x] **Golden:** re-signing a stock tune that is already signed gives an identical signature at 0x174–0x1B3. Raw RSA is deterministic, so this is the strongest available check.
30. [x] **Golden:** sign after `CorrectParameterChecksums` (the same order as `FlashDME_Data`). The output matches the stock file.
31. [x] Synthetic: the MD5 covers the listed segments in table order (count at 0x130, starts at 0x134 + 8i minus 0xFFF40000, lengths at 0x144 + 4i). Reordering the segment data changes the signature.
32. [x] Synthetic: changing a byte outside all signed segments leaves the signature unchanged, and changing one inside a segment changes it.
33. [x] Signature byte order: each 4-byte word of the little-endian RSA result is byte-swapped into the file. Check this against a hand-computed `ModPow` for a fixed hash.
34. [x] Verify the signature with the public key, if the exponent can be determined (try e = 65537 and e = 3 against the modulus): `ModPow(sig, e, n) == MD5(segments)`. If neither works, drop this item. **Result: e = 7** (neither 65537 nor 3 works; found by searching e < 300000).
35. [x] Only bytes 0x174–0x1B3 change.

## Phase 6: Program signature (`SignMS45Program`)

36. [x] **Golden:** re-signing a stock flash + MPC pair gives an identical signature at 0x60074–0x600B3.
37. [x] **Golden:** the full `Flashfull` pipeline (`CorrectProgramChecksums`, then `SignMS45Program`, then slice `0x60000` with length `0x9FF40`) gives the stock bytes for that region.
38. [x] Synthetic: segments with start < 0xFFF00000 are hashed from `mpc`, and the rest from `flash` with `- 0xFFF00000`.
39. [x] Synthetic: changing an MPC byte inside a signed segment changes the signature, so the MPC really is covered.
40. [x] Only bytes 0x60074–0x600B3 of `flash` change, and `mpc` isn't modified.

## Phase 7: Security access (`GetSecurityAccessMessage`)

41. [x] The output is 25 + 65 = 90 bytes. The first 25 bytes equal the fixed EDIABAS header, and the last byte is `0x03`.
42. [x] **Characterisation:** fixed `userID`, `serialNumber` and `seed` produce a known 90-byte message. Capture this vector once from a session that worked on hardware. **Note: the stored vector was captured from the current code (cross-checked against an independent MD5/ModPow calculation in items 43-44), not from a hardware session. Replace it when you have one.**
43. [x] The hash input is `userID ++ serialNumber ++ seed`. Changing any of the three changes the payload.
44. [x] The payload words are byte-swapped in the same way as the signing code (shared expectation with item 33).
45. [x] `RequestSecurityAccess` takes the serial from the last 5 bytes minus the final byte (`Skip(len-5).Take(4)`). Extract this into a helper and test it with a sample `_TEL_ANTWORT` reply.

## Phase 8: Layout validation (`ValidateParameterLayout`, `ValidateProgramLayout`)

46. [x] **Golden:** stock tune, flash and MPC files all pass (return `null`).
47. [x] Parameters: `null` or a buffer shorter than `flashedLength` gives "file too short".
48. [x] Parameters: a checksum segment count of 0, 2 or 16 is rejected, and only 1 is accepted (see `TODO-bugs.md` #1).
49. [x] Parameters: a checksum segment with start < 0xFFE40000, end < start, or end past `flashedLength` is rejected. An end at exactly `flashedLength - 1` is accepted.
50. [x] Parameters: a signature segment count of 0 or 17 is rejected.
51. [x] Parameters: a signature segment with start < 0xFFF40000, length 0, length > `int.MaxValue`, or start + length past `flashedLength` is rejected. Start + length exactly equal to `flashedLength` is accepted.
52. [x] Parameters: values near the `uint` limit (e.g. start `0xFFFFFFFF`, length `0xFFFFFFFF`) don't wrap around and slip through. This checks the `ulong` arithmetic.
53. [x] Program: a wrong external size (≠ 0x100000) or a wrong MPC size (≠ 0x70000) is rejected, and so are `null` buffers.
54. [x] Program: each of the four checksum ranges (0x60008/0x60010, 0x6000C/0x60014, 0x60348/0x6034C, 0x60350/0x60354) is rejected independently when out of range, for both the external and the MPC branch.
55. [x] Program: signature segment count and length limits, and the MPC versus external bounds, with the same edge cases as items 50–52.
56. [x] Every rejection message names the segment and the offending values. Check the text so that the UI status stays useful.
57. [x] **Property-style check:** for each image accepted by the validators (random tables within limits), the checksum and signing functions don't throw and don't read past the end of a buffer. Validation and processing must agree on the layout.

## Phase 9: File and DME match checks (`MainWindow.Verify*Match`)

Move these into a static class without UI dependencies (e.g. `ImageChecks`) so they can be tested without an Avalonia window.

58. [x] `VerifyParameterMatch`: the tune SW ref at 0x10 (12 ASCII bytes) matches when `SW_Ref` contains it, and doesn't match otherwise.
59. [x] `VerifyParameterMatch`: a blank `SW_Ref` gives a mismatch, and so does a tune whose 12-byte field has trailing NUL or space padding. A null `SW_Ref` can't reach it, because `GetResult_String` returns `""`.
60. [x] `VerifyProgramMatch`: the program HW ref at 0x6031C matches `0044560` (MS45.0) and `0044570` (MS45.1), and each one doesn't match the other DME. For a blank `HW_Ref`, see item 87 (`TODO-bugs.md` #3).
61. [x] `VerifyFlashMPCMatch`: a flash number exactly 500 above the MPC number matches. Differences of 499 and 501, MPC > flash, and equal numbers don't match.
62. [x] `VerifyFlashMPCMatch`: non-numeric, empty or NUL-padded strings are a mismatch, not an exception.
63. [x] **Golden:** a stock flash + MPC pair from the same software version matches.

## Phase 10: File loading rules

Extract the length and slicing rules from `LoadFile_1`, `LoadFile_2` and `FlashDME_Data` into pure functions first.

64. [x] Tune lengths 0x1D000 and 0x20000 are accepted, and 0x1CFFF and 0x20001 are rejected.
65. [x] A full flash is accepted only at exactly 0x100000 bytes, and an MPC only at exactly 0x70000 bytes.
66. [x] Tune slice selection: when the "full bin" box is ticked or the file is larger than 0x40000, the image used is `[0x40000, +0x1D000)`. Otherwise the whole file is used. A 1 MB file with the box unticked still takes the slice.
67. [x] A tune file between 0x1D000 and 0x20000 bytes is passed to validation with `flashedLength = 0x1D000`. Confirm that bytes after 0x1D000 are never sent to the DME (`FlashBlock` writes exactly 0x2040000–0x205CFFF).

## Phase 11: EDIABAS packet building

Extract the byte-array builders from `FlashBlock`, `EraseECU` and `ReadMemory` into pure functions first. These tests guard the flash addresses, which is the area of highest risk.

68. [x] Erase command: 22 bytes, `[0]=1`, `[4]=0xFE`, little-endian length at 13 and start at 17, and all other bytes zero. Test it with 0x2040000/0x20000 and 0x2060000/0xA0000.
69. [x] Flash address command: 22 bytes, `[0]=1`, `[21]=3`, length at 13 and start at 17.
70. [x] Flash data chunking: a block of length L is split into ⌈L/0xFD⌉ packets. Every packet except the last carries 0xFD bytes, the last carries `L mod 0xFD` (or 0xFD). `header[13]` equals the chunk length, `header[17..20]` equals the chunk address, and each packet ends with `0x03`.
71. [x] Chunking: when the packet payloads are joined together they equal the input exactly, with no gaps, overlaps or off-by-one at the end. Test it for the parameter block (0x1D000), the program block (0x9FF40) and the MPC (0x70000).
72. [x] Chunking: a block exactly divisible by 0xFD. A 1-byte block makes the progress calculation throw `DivideByZeroException`, but no caller passes one (the ranges are fixed), so this isn't a bug today. If the progress calculation is extracted, add a guard and test it.
73. [x] Read chunking (`ReadMemory`): chunks of 254 bytes and a shorter final chunk. Check the argument string format `"<segment>;<start>;<len>"` and that the total byte count equals `end - start + 1` for ROMX 0x40000–0x5CFFF, ROMX 0x00000–0xFFFFF and LAR 0x00000–0x6FFFF.
74. [x] **Constants:** assert the flash and erase address constants used by `FlashDME_Data` and `Flashfull` (0x2040000–0x205CFFF, 0x2060000–0x20FFF3F, MPC 0–0x6FFFF) and the program slice (0x60000, 0x9FF40). Any change then needs a deliberate test update.

## Phase 12: Result parsing and miscellaneous

75. [x] `GetResult_String` / `GetResult_ByteArray`: return the matching result, return the default (`""`/`null`) for a null result set or a missing name, and, when the name appears in several sets, return the last one in key order. Build `EdiabasNet.ResultData` fixtures, or put an adapter in between if the type can't be constructed.
76. [x] `GetResult_ByteArray`: a matching name whose `OpData` is null doesn't throw. Optional hardening: EdiabasLib never produces null `OpData` for job results, so this isn't a bug today.
77. [x] `Global.ExpandHome`: `~` and `~/Ediabas/Ecu` expand to the user profile, while `~user/x`, absolute paths, relative paths and `null` stay unchanged.
78. [x] `SleepInhibitor.Acquire` returns a disposable object even when `systemd-inhibit` isn't on `PATH`, and disposing it twice doesn't throw.
79. [x] Code page 1252 is available after `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)`. This is a smoke test for the startup requirement EdiabasLib has.

## Phase 13: Regression tests for `TODO-bugs.md`

Each test should fail on the current code and pass once the bug is fixed. Until the fix lands, mark the test skipped and link it to the bug number.

**Bug #1: the tune checksum's initial value overlaps the segment table when there is more than one segment**

80. [x] `ValidateParameterLayout` rejects a tune whose checksum segment count (at 0x104) is 2 or more, with "unsupported checksum segment count". Use the synthetic case that confirmed the bug: segments `0xFFE40200–0xFFE40FFF` and `0xFFE41000–0xFFE41FFF`. (The fix is in; this test fails on the old code.)
81. [x] **Golden:** every stock tune in `Resources/` has a checksum segment count of 1 and initial value `0xFFFFFFFF` at 0x110, and `ValidateParameterLayout` accepts it. This was checked by hand on 104 images from the pazi88 repo (see `TODO-bugs.md` #1); this test makes the check permanent. **Result:** passes on all 105 tune images in `Resources/` (the 104 from the pazi88 repo plus our own `stock_tune.bin`).
82. [x] **Golden, across the pazi88 repo:** for every tune image (tune files plus the 0x40000 slice of full flashes), `CorrectParameterChecksums` and `SignMS45Parameters` reproduce the stored checksum and signature, and for every full-flash + MPC pair matched by `VerifyFlashMPCMatch`, program checksums 1 and 2 and the program signature are reproduced. A hand-run scan currently gives 104/104 tune images and 14/14 pairs. **Result:** passes on all 105 tune images and all 14 matched flash + MPC pairs in `Resources/`.

**Bug #2: loaded files stay flashable after a different DME is identified**

Before writing these tests, extract the identity and loaded-file state from `MainWindow` into a testable class (e.g. `FlashSession`, with `ApplyIdent(...)`, `LoadTune(...)`, `CanFlashTune`, `CanFlashProgram`).

83. [x] Identify DME A, load a tune that matches A, then identify DME B with a different `SW_Ref`. Afterwards no tune is loaded (or the match check runs again and reports a mismatch), and the tune can't be flashed without confirming the warning again.
84. [x] Identify A, load a full flash and MPC that match A, then identify B with a different `HW_Ref`. Afterwards no program is loaded (or it is checked again), and the full flash can't be started.
85. [x] Identifying the **same** DME again keeps the loaded files. Write down the chosen behaviour, so a user isn't forced to reload the file after a harmless re-ident.
86. [x] `FlashDME_Data` and `Flashfull` refuse to start when `Global.filesCheckedFor` doesn't equal `Global.CurrentIdentity()`, including when the current identity is null, and they do so before any EDIABAS job is sent. Also test `Global.CurrentIdentity()`: it returns null for a blank HW ref, and `VIN|HW|SW` otherwise, with a blank SW ref allowed. **Limit:** tested at session level (`FlashSession.FilesMatchCurrentIdentity`, `CurrentIdentity`, and `Global.CurrentIdentity` forwarding). `MainWindow.FlashDME_Data`/`Flashfull` call that check as their first step, before any EDIABAS job, but that ordering needs a window and isn't unit tested.

**Bug #3: a failed or partial ident leaves the buttons enabled, and a blank HW ref matches everything**

87. [x] `VerifyProgramMatch(flash, "")` and `VerifyProgramMatch(flash, null)` return `false`. Currently `""` returns `true`, because `Contains("")` is always true.
88. [x] `VerifyParameterMatch(tune, "")` and `VerifyParameterMatch(tune, null)` return `false` (no exception for `null`).
89. [x] After a successful ident, a second ident in which `hardware_referenz_lesen` fails (blank HW ref) disables Read, Load and both Flash actions, clears the stored identity and drops the loaded files. If only `daten_referenz_lesen` fails (blank SW ref), ident still **succeeds**, so recovery flashing stays possible, and the tune match check reports a mismatch (see `TODO-bugs.md` #3).
90. [x] After a successful ident, a second ident in which `DIAGNOSEPROTOKOLL_LESEN` fails (the early-return path) disables Read, Load and both Flash actions. It must not leave the old identity on screen with new values in `Global`.
91. [x] After a successful MS45.1 ident, identifying an unsupported HW ref (e.g. an MS43 ref) disables Read, Load and both Flash actions.

## Phase 14: ROM test sum and offline Validate / Fix checksums (`ChecksumReport`)

92. [x] ROM test sum calculation: seed only for a zero window, carry into the high word, bytes outside 0x240–0x7C7 ignored, written big-endian at the version's offset and nowhere else, unknown version left unchanged, offset table pinned.
93. [x] **Golden:** every entry in the ROM test sum offset table has a stock file in `Resources/` whose stored sum matches, and correction leaves every stock file unchanged. **Result:** all 8 versions confirmed, on 103 tune images. `0044560BG20S` and `0044570LG23S` don't store the sum there and aren't in the table.
94. [x] Validate: a synthetic valid tune is all OK. An edit outside the ROM window fails only the CRC and the signature; an edit inside it fails all three. An unknown version shows the ROM sum as not checked. A table offset that doesn't hold a sum, or an invalid layout, fails, and Fix refuses.
95. [x] Fix: every check is OK afterwards, only the edit and the checksum fields differ, the input is untouched, and a second Fix changes nothing. For a full flash it gives the same tune bytes as fixing the tune file. A program edit is restored and the MPC isn't touched. A mismatched flash/MPC pair is refused, and without an MPC the program checks aren't run.
96. [x] `FixToFile` writes the fixed file through a temporary file, checks it again, never overwrites the input, and writes nothing when Fix refuses.
97. [x] **Golden:** every stock tune image validates with no failures, and every matched flash + MPC pair validates all OK with nothing for Fix to change.

## Phase 15: Checksum gate on Load File

98. [x] `.bin` only: `FileRules.IsBinFile`, `BinSavePath`, and a non-`.bin` load is rejected and drops the previously loaded file.
99. [x] `ValidateEcuImage`: valid synthetic images pass; blank, bad software or hardware reference, bad layout, bad program number and mixed variants are rejected with the reason. **Golden:** every file in `Resources/` passes.
100. [x] A file for the other variant than the identified DME is rejected without a prompt (this replaced the "program does not match DME hardware" prompt).
101. [x] Gate: wrong checksums disable flashing and enable Fix; Fix then reload enables flashing; an unfixable ROM sum leaves both off; an unknown software version with a valid CRC and signature is flashable; re-ident keeps the state.

## Still needs real hardware (not unit-testable)

These items stay as manual checks. Tests above don't replace them:

- Ident, read, tune flash and full flash against a real MS45.0 and MS45.1, for both BMW-FAST and non-FAST protocols.
- Whether the DME accepts security access, and whether it accepts the checksums and signatures after a flash (`FLASH_SIGNATUR_PRUEFEN`).
- Recovery after an interrupted flash.
