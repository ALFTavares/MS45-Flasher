# Resources

Everything the project needs besides code goes here. Put new resources in this folder, in a subfolder that says what they are.

| Folder | What | In git? |
| --- | --- | --- |
| `StockROMs/` | Stock MS45 dumps from [pazi88/Siemens_ms45_RR-definitions](https://github.com/pazi88/Siemens_ms45_RR-definitions), sorted by DME type and kind | No (`*.bin` is gitignored, BMW firmware) |
| `Own/` | Dumps that did not come from that repo (e.g. our own `stock_tune.bin`) | No (`*.bin` is gitignored) |
| `udev/` | Rule that lets the app change the cable's USB latency timer while it runs (see the file for install steps) | Yes |
| `fetch_stock_roms.py` | Recreates `StockROMs/` | Yes |

## StockROMs

```
StockROMs/<MS45.0 | MS45.1>/<tunes | full-flash | mpc>/<original file name>
StockROMs/SOURCE.txt     repo, commit, and a SHA-256 for every file
```

- `tunes`: 0x1D000 bytes (the parameter block).
- `full-flash`: 0x100000 bytes (the external flash, ROMX 0x00000-0xFFFFF).
- `mpc`: 0x70000 bytes (the CPU-internal flash, LAR 0x00000-0x6FFFF).

Create or refresh it with `python3 Resources/fetch_stock_roms.py` (needs `git` and network access). The script sorts every file by size and by the DME type found inside it, so the layout is rebuilt the same way each time. Current contents: 85 tunes, 19 full flashes and 4 MPC images (the upstream repo's own README mentions a different count).

## Own

`Own/tunes/stock_tune.bin` is the tune used by the checksum and signature golden tests. It is not in the pazi88 repo.

## Used by

The golden unit tests (`MS45 Flasher.Tests`). They scan every `.bin` under this folder and skip, with a message, when it is empty. See `TODO-unit-tests.md`.
