# EdiabasLib.dll

`EdiabasLib.dll` here is a **modified version of [EdiabasLib](https://github.com/uholeschak/ediabaslib)** by Ulrich Holeschak, built for `net10.0` (Linux). It is licensed under the GNU GPL v3, the same as this project.

- Source: [ALFTavares/ediabaslib](https://github.com/ALFTavares/ediabaslib), commit [`86b57b7`](https://github.com/ALFTavares/ediabaslib/commit/86b57b7ce3b172ff3fb4463f2c01fd704f18aade) on the `net10-linux` branch (upstream `e628f64` plus the change in `build/ediabaslib-net10-linux.patch`).
- Changes from upstream: adds a cross-platform `net10.0` target that uses serial-port OBD only, and leaves out Bluetooth LE, which is Windows-only.
- Same file as the [`net10-linux-e628f64` release](https://github.com/ALFTavares/ediabaslib/releases/tag/net10-linux-e628f64). SHA-256: `d835da3721b4efe1727c9d42fc88ecf7402322beb14c8174199d9dfd9b07bf68`. Informational version: `1.0.0+86b57b7ce3b172ff3fb4463f2c01fd704f18aade`.

To update it, rebuild from the fork (steps in the [project README](../README.md)), replace the DLL, and update the commit, checksum and version above.
