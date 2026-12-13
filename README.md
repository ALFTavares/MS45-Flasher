# MS45 Flasher
Tool to read and flash the MS45 DME. Can read/write full and partial binaries from the MS45.0 and MS45.1. It will automatically correct checksums and sign files that are flashed to the DME. A loaded file can only be flashed once its checksums are right; "Fix Checksums" corrects them in a copy (see [docs/checksums.md](docs/checksums.md)). Only `.bin` files are loaded and saved.


### Prerequisites
This application targets .NET 10 on Linux (developed for Arch Linux) and uses Avalonia for its UI.
Install the SDK with `sudo pacman -S dotnet-sdk` (or just `dotnet-runtime` to run a prebuilt copy).

EdiabasLib upstream only ships Windows/.NET Framework/Android builds, so this project uses a Linux `net10.0` build from the fork [ALFTavares/ediabaslib](https://github.com/ALFTavares/ediabaslib). **A built copy is included at `lib/EdiabasLib.dll`**, so a fresh clone builds as is; `lib/README.md` says exactly which source it came from. The same file is attached to the fork's [`net10-linux-e628f64` release](https://github.com/ALFTavares/ediabaslib/releases/tag/net10-linux-e628f64).

To **build it yourself** instead, use the fork's `net10-linux` branch:

```
git clone -b net10-linux https://github.com/ALFTavares/ediabaslib.git
cd ediabaslib
dotnet build EdiabasLib/EdiabasLib/EdiabasLib.csproj -c Release -p:TargetFrameworks=net10.0
cp EdiabasLib/EdiabasLib/bin/Release/net10.0/EdiabasLib.dll /path/to/MS45-Flasher/lib/
```

That branch is upstream commit `e628f64` plus one commit that adds a `net10.0` target and leaves out Bluetooth LE support, which only works on Windows. The same change is in `build/ediabaslib-net10-linux.patch`, if you'd rather apply it to an upstream clone yourself. EdiabasLib is GPLv3, like this project.

Build the app with (pass `-p:EdiabasLibPath=/path/to/EdiabasLib.dll` to use a DLL elsewhere):

```
dotnet build "MS45 Flasher.sln" -c Release
```

Any INPA-compatible OBDII cable should work with this application. Your user needs access to the serial device: `sudo usermod -aG uucp $USER` on Arch, then log out and back in.
The cable latency should be 1ms. For FTDI-based cables the app sets it to 1ms while it uses the cable and puts the old value back afterwards; install the udev rule in `Resources/udev/` so it's allowed to. Steps are in [docs/cable-setup.md](docs/cable-setup.md).

The application assumes you have an ediabas installation in the default directory along with E46, E60, E65, E83, or E85 daten files.
If you don't have / want Ediabas installed, you will need to find a copy of MS450DS0.prg or 10MDS45.prg, and set the .config file to reflect the directory and filename of those files.
Most of my testing has been with MS450DS0.prg, so I recommend using that.


### Launching
The repository root has a launcher for each platform. Each one builds the app in Release if needed, then starts it. If the build fails, the app is not started and the errors are shown.

- **Linux:** double-click `MS45 Flasher.desktop`. The first time, Plasma (or your file manager) asks whether to trust or run it. It rebuilds only when a file under `MS45 Flasher/` or `lib/` has changed since its last successful build, so delete `MS45 Flasher/obj/.launcher-built` to force a rebuild. It works from wherever the repository is cloned.
- **Windows:** double-click `MS45 Flasher.cmd`. It needs the .NET 10 SDK and `lib\EdiabasLib.dll`. A console window shows the build (which is quick when nothing has changed), then closes once the app starts. Windows support is untested. The default `Port` and `ecuPath` are Linux paths, so set them to something like `COM3` and `C:\EDIABAS\Ecu`. On Windows nothing stops the PC from sleeping, so turn sleep off before flashing.

The launchers rebuild the app, and each build overwrites `MS45 Flasher.dll.config`. If you use them, make your settings changes in `MS45 Flasher/App.config` instead.


### Usage
Change the settings as necessary in `MS45 Flasher/App.config`. Every build copies it to `MS45 Flasher.dll.config` next to the app, so changes made only in the copy are lost on the next build. Editing the copy directly is fine for a prebuilt copy you don't rebuild.
Default port is /dev/ttyUSB0, default sgbd directory is ~/Ediabas/Ecu (if that folder doesn't exist, the app uses an `ediabas/Ecu` folder in the project, which is gitignored), and default sgbd is D_Motor.GRP (should automatically resolve to MS450DS0.prg if connected to an MS45 DME)



##### Identify your DME
Start the application, connect your interface to your OBDII port, and click "Ident DME"
If successful, the application should autopopulate some information from your DME

##### Reading your DME
For the tune, simply click "Read DME". 

If you would like to backup your full flash, check the "full binary" checkbox before clicking "Read DME"
A full backup will result in two files. The _Flash file is the external flash of your DME, and the _mpc file contains the data that's internal to the CPU. You need both of these

What each file name means, what the files contain and how they relate is explained in [docs/read-files.md](docs/read-files.md). More documentation is in [docs/](docs/README.md).

Save the file(s) whereever you like

##### Flashing your DME
It is *highly recommended* you make a full backup before you flash your DME

To flash a tune: 
* Click "Load File"
* Open the tune you'd like to flash
* If the status says the checksums are wrong, click "Fix Checksums". It saves `<name>_fixed.bin` and loads it
* Click "Flash Tune". 

If successful, your DME should reboot and the application status should reflect "Flash Successful"

To flash a full binary: 
* Check the "Full Binary" checkbox
* Click "Load File" and open the file that contains the external flash you'd like to use
* Click "Load File 2 (MPC)" and open the file that contains the mpc flash you'd like to use
* If the status says the checksums are wrong, click "Fix Checksums"
* Click "Flash Program"
* **NOTE**: If the files do not match, you can render your DME unbootable. The application does do some basic checking, but it may not be fool proof

If the program version you flashed is different than what was on there before, you will also have to flash a tune. You can simply click "Flash Tune" to use the one embedded within the full file, or you can uncheck the checkbox and load an appropriate tune of your choice. 


## Unit tests

Run with `dotnet test "MS45 Flasher.sln"`. The golden tests need stock BMW dumps, which can't be committed. They live in the gitignored `Resources/` folder and are recreated with:

```
python3 Resources/fetch_stock_roms.py
```

This downloads the `Stock ROMs/` from https://github.com/pazi88/Siemens_ms45_RR-definitions (MS45.0 and MS45.1) and sorts them into `Resources/StockROMs/<MS45.0|MS45.1>/<tunes|full-flash|mpc>/`. Tests that need a dump are skipped, not failed, when it is missing. See `Resources/README.md` for the layout.

## Built using

* [EdiabasLib](https://github.com/uholeschak/ediabaslib) - Used to communicate with the DME

## Acknowledgments

* Hassmaschine has been a tremendous help in disassembling the DME and understanding the how the code generally works. I likely never would have done much with the MS45 without his help
* See also the list of [contributors](https://github.com/terraphantm/MS45-Flasher/contributors) who participated / will participate in this project.


If this application has been useful for you and you would like to go a bit further with tuning, please consider checking out [bimmerlabs](https://www.bimmerlabs.com). The site is still growing, but our goal is to allow full control of most BMW DMEs. 

## License

This project is licensed under The GNU General Public License v3.0 - see the [LICENSE](LICENSE) file for details

## Disclaimer: 
This program is inherently invasive, and can render your DME unbootable and your car undriveable. Care must be taken when using this application. In no respect shall the authors or contributors incur any liability for any damages, including, but limited to, direct, indirect, special, or consequential damages arising out of, resulting from, or any way connected to the use of the application, whether or not based upon warranty, contract, tort, or otherwise; whether or not injury was sustained by persons or property or otherwise; and whether or not loss was sustained from, or arose out of, the results of, the item, or any services that may be provided by the authors and contributors.
