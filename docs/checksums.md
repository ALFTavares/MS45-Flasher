# Checksums

**Load File** checks the checksums and signatures of the file you load. **Flash Tune** and **Flash Program** only become active when they are right, so a file with wrong checksums can't go to the car.

## Flashing an edited tune

1. **Identify DME**, **Read DME** and save the `.bin`.
2. Edit it (e.g. in TunerPro).
3. **Identify DME**, then **Load File** with the edited file.
4. The status line says whether the checksums are right:
   - **checksums OK:** Flash Tune is active. Nothing is written.
   - **checksums wrong:** a dialog lists the checks, and **Fix Checksums** is active.
5. Press **Fix Checksums**. It writes `<name>_fixed.bin` next to your file, loads it and checks it again. Flash Tune becomes active. The original is never overwritten.

## Which files

Only `.bin` files are loaded and saved. (**Load SGBD** still opens `.prg`; that is the EDIABAS ECU description, not a DME image.) A file is rejected if it isn't an MS45 image (blank, another ECU, broken download) or is for the other variant (MS45.0 / MS45.1) than the identified DME.

| File | What is checked |
| --- | --- |
| Tune file (0x1D000–0x20000 bytes) | The tune checks below. Only the first 0x1D000 bytes (the part that gets flashed) are checked; any bytes after that are kept as they are. |
| Full flash (0x100000 bytes) | The tune checks on the tune at 0x40000. With the MPC file loaded (**Load File 2**), the program checks too. Without it, they show as "not checked". |

Flash Tune needs the tune checks to pass; Flash Program needs the program checks to pass.

## The checks

Offsets are in the tune (add 0x40000 in a full flash) or in the full flash file.

| Check | Stored at | Covers |
| --- | --- | --- |
| ROM test sum | depends on the software version, see below | 64-bit sum of the 32-bit words at tune 0x240–0x7C7 |
| Tune checksum (data CRC) | tune 0x100 | CRC-32 over the segment in the table at 0x104 (stock: tune 0x200 to the end) |
| Tune signature | tune 0x174–0x1B3 | RSA signature over the segments in the table at 0x130 |
| Program checksum 1 | flash 0x60000 | CRC-32 over the MPC and the program in the external flash |
| Program checksum 2 | flash 0x60340 | Same, with its own table |
| Program signature | flash 0x60074–0x600B3 | RSA signature over the MPC and the program |

Each check runs the same correction code that **Flash Tune** and **Flash Program** use on a copy of the file, and compares the result with what is stored. So "OK" means the flasher would write exactly these bytes.

A check can also fail without a value to compare:
- **Layout:** the segment tables point outside the file.
- **ROM test sum location:** a known software version, but no sum at its offset.

Then Fix Checksums stays off and the status line says why.

### ROM test sum

Where the ROM test sum is stored depends on the software version (the 12 characters at tune offset 0x10). It is only checked and written for these versions:

| Software | Offset in the tune |
| --- | --- |
| 0044560BL00S | 0x587C |
| 0044560BL30S | 0x589C |
| 0044560BM00S | 0x5780 |
| 0044560BN00S | 0x57AC |
| 0044560BO00S | 0x5820 |
| 0044570LM00S | 0x5714 |
| 0044570LN00S | 0x5740 |
| 0044570LO00S | 0x57DC |

Each offset was confirmed on every stock dump of that version available to the project. For any other version the check shows "not checked" and nothing is written there.

Flash Tune itself doesn't correct the ROM test sum, which is one reason a file has to pass the check before it can be flashed.

## Fixing

**Fix Checksums** works like this:
1. It's only active when a check failed and everything that failed can be corrected.
2. It writes `<name>_fixed.bin` next to the loaded file, asking first if that file already exists. It never changes the original or the MPC file.
3. It loads the new file in place of the original, with the same questions as **Load File**, and checks it again.
4. It shows which fields it changed.

The order is ROM test sum → tune checksum → tune signature → program checksums → program signature, because each one covers the ones before it. The MPC file is never changed: all program checksum fields are in the external flash.

Passing these checks doesn't prove a car will accept the file. The DME runs its own check after flashing (`FLASH_SIGNATUR_PRUEFEN`).
