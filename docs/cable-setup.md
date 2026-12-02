# Cable setup (Linux)

## Serial port access

Your user needs to be allowed to open the cable's serial port (`/dev/ttyUSB0`). On Arch it belongs to the `uucp` group:

```
sudo usermod -aG uucp $USER
```

Log out and back in for it to take effect. `id -nG` should then list `uucp`.

## USB latency timer

FTDI-based cables have a USB latency timer, 16 ms by default. At 16 ms some replies from the DME come back garbled (`EDIABAS_IFH_0003`). Reads still finish because failed chunks are asked for again, but slowly. At 1 ms they're clean and about twice as fast: a parameter read takes about 67 s instead of 115 s.

Other programs that use the same cable may need 16 ms, so MS45 Flasher doesn't change the timer for good. For each operation that talks to the DME (Identify, Read, Flash) it:

1. reads the current value, and does nothing if it's already 1 ms;
2. checks that no other process has the port open, and leaves the timer alone if one does (the status line says so);
3. sets 1 ms;
4. puts the old value back when the operation ends, also if the app exits or crashes during it, unless something else has changed the value in the meantime.

Only root can write the timer by default. The udev rule below lets the `uucp` group write it, which lets the app make the change. **The rule doesn't set any value**; it only changes who may write the file.

### Install the rule

From the repository root:

```
sudo install -m 644 Resources/udev/99-ms45-flasher-latency.rules /etc/udev/rules.d/
sudo udevadm control --reload
sudo udevadm trigger --subsystem-match=usb-serial --action=add
```

The last command applies the rule to a cable that's already plugged in. Unplugging and replugging the cable does the same.

### Check it worked

```
ls -l /sys/bus/usb-serial/devices/ttyUSB0/latency_timer
```

It should show group `uucp` with group write permission:

```
-rw-rw-r-- 1 root uucp 4096 ... latency_timer
```

Without the rule it shows `-rw-r--r-- 1 root root`. `cat` on the same file shows the current value, which stays at 16 while the app isn't using the cable.

If the app can't write the timer it says "Couldn't set the USB latency timer to 1 ms … install Resources/udev/99-ms45-flasher-latency.rules" in the status line, and carries on at the current value.

### Remove the rule

```
sudo rm /etc/udev/rules.d/99-ms45-flasher-latency.rules
sudo udevadm control --reload
```

Then unplug and replug the cable so the file goes back to root-only.

### Limits

- The rule applies to every FTDI cable (`ftdi_sio` driver), not only this one. It only grants write access to the latency timer, nothing else.
- The app spots other programs using the cable through `/proc`, so it only sees your own processes. A program running as another user or as root isn't detected.
- Non-FTDI cables have no latency timer; the app then leaves the cable as it is.
