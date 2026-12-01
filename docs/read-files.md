# Read files

"Read DME" saves one file or two, depending on the **Full Binary** checkbox:

| Full Binary | Files saved |
| --- | --- |
| Unchecked | `<VIN>_<HW ref>.bin` |
| Checked | `<VIN>_<HW ref>_Flash.bin` and `<VIN>_<HW ref>_MPC.bin` |

For example, a read of an MS45.0 might save `A123456_0044560.bin`, or `A123456_0044560_Flash.bin` and `A123456_0044560_MPC.bin`.

## What the name means

- **`<VIN>`**: the short VIN, i.e. the last 7 characters of the car's VIN, as stored in the DME (`AIF_FG_NR`). A car with VIN `WBAXX00000A123456` gives `A123456`.
- **`<HW ref>`**: the DME's hardware reference. `0044560` is an MS45.0, `0044570` is an MS45.1.
- **`_Flash` / `_MPC`**: which memory chip a full read came from (see below). A tune read has no suffix.

## What each file holds

The MS45 keeps its software on two chips: an external flash chip and the flash inside the CPU (an MPC555). Addresses below are offsets in the file.

| File | Size | Contents |
| --- | --- | --- |
| `<VIN>_<HW ref>.bin` | 0x1D000 bytes (116 KB) | **The tune only**: the parameter/calibration block (maps, limits and so on). Read from the external flash at 0x40000–0x5CFFF. Its data reference, the same SW ref "Identify DME" shows (e.g. `0044560BM00S0QA1G`), is at offset 0x10. |
| `<VIN>_<HW ref>_Flash.bin` | 0x100000 bytes (1 MB) | **The whole external flash chip**: the tune at 0x40000–0x5CFFF and the program from 0x60000. The HW ref is at 0x6031C. |
| `<VIN>_<HW ref>_MPC.bin` | 0x70000 bytes (448 KB) | **The CPU's internal flash**: the rest of the program. |

## How the files relate

- **The tune file is a slice of the `_Flash` file.** It is byte-for-byte the same as the `_Flash` file from offset 0x40000 for 0x1D000 bytes. It is a convenient copy of the tune, not extra data.
- **`_Flash` and `_MPC` are one program and must be used as a pair.** The `_Flash` file has a 10-digit program number at 0x60310 and the `_MPC` file one at 0x100. Files from the same program differ by exactly 500 (e.g. `6577365628` and `6577365128`). The app checks this before a program flash and warns when they don't match.

## Which file to load for each flash

- **Tune flash** (Full Binary unchecked): load the tune file. A 1 MB `_Flash` file also works: the app cuts out the tune at 0x40000 itself. Only the DME's tune area is erased and rewritten (flash addresses 0x2040000–0x205CFFF).
- **Full program flash** (Full Binary checked): load the `_Flash` file and the matching `_MPC` file. The app rewrites the external flash from 0x60000 plus the whole MPC. It never writes the external flash below 0x40000, so that part of the `_Flash` file is only there to make the backup complete.

## Keeping a backup

Keep all three files from your own car somewhere safe as its stock backup. The `_Flash` + `_MPC` pair is the complete one: it is what you restore from if a program flash goes wrong. The tune file is the one tuners and XDF map definitions usually work with.
