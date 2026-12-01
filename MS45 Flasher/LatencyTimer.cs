using System;
using System.Collections.Generic;
using System.IO;

namespace MS45_Flasher
{
    //Switches the cable's FTDI USB latency timer to 1 ms while this app uses the cable, and puts the old value back afterwards.
    //K-line replies get garbled at the 16 ms default (EDIABAS_IFH_0003), but other programs on the same cable may need 16 ms,
    //so the change only lasts for one operation and is skipped while another process has the port open.
    //Writing the timer needs the udev rule in Resources/udev (it only grants the uucp group write access; it sets nothing).
    internal sealed class LatencyTimer : IDisposable
    {
        internal const int WantedMs = 1;

        private static readonly object Sync = new object();
        private static LatencyTimer _active; //Restored on process exit if an operation is cut short

        static LatencyTimer()
        {
            AppDomain.CurrentDomain.ProcessExit += (s, e) => RestoreActive();
            AppDomain.CurrentDomain.UnhandledException += (s, e) => RestoreActive();
        }

        private readonly string _timerPath;
        private readonly int _originalMs;
        private bool _restored;

        //Null when nothing was changed. Message says why it wasn't (null when there was nothing to do).
        public string Message { get; }
        public bool Changed => _timerPath != null && !_restored;

        private LatencyTimer(string timerPath, int originalMs, string message)
        {
            _timerPath = timerPath;
            _originalMs = originalMs;
            Message = message;
        }

        public static LatencyTimer Apply(string port) => Apply(port, "/sys/bus/usb-serial/devices", "/proc", Environment.ProcessId);

        internal static LatencyTimer Apply(string port, string sysfsDevices, string procRoot, int ownPid)
        {
            string device = ResolveDevice(port);
            string timerPath = Path.Combine(sysfsDevices, Path.GetFileName(device), "latency_timer");
            int? current = Read(timerPath);
            if (current == null)
                return new LatencyTimer(null, 0, null); //No such timer: not an FTDI cable, not Linux, or not plugged in
            if (current == WantedMs)
                return new LatencyTimer(null, 0, null);

            int? otherPid = FindOtherUser(device, procRoot, ownPid);
            if (otherPid != null)
                return new LatencyTimer(null, 0, $"{port} is in use by process {otherPid}; the USB latency timer was left at {current} ms");

            try
            {
                File.WriteAllText(timerPath, WantedMs.ToString());
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                return new LatencyTimer(null, 0, $"Couldn't set the USB latency timer to {WantedMs} ms (it is {current} ms): install Resources/udev/99-ms45-flasher-latency.rules");
            }

            LatencyTimer timer = new LatencyTimer(timerPath, current.Value, null);
            lock (Sync)
                _active = timer;
            return timer;
        }

        public void Dispose()
        {
            lock (Sync)
            {
                if (_timerPath == null || _restored)
                    return;
                _restored = true;
                if (_active == this)
                    _active = null;
                //Only undo our own change: if someone else has set another value meanwhile, leave theirs
                if (Read(_timerPath) != WantedMs)
                    return;
                try
                {
                    File.WriteAllText(_timerPath, _originalMs.ToString());
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    Console.Error.WriteLine("Couldn't restore the USB latency timer to " + _originalMs + " ms: " + ex.Message);
                }
            }
        }

        private static void RestoreActive()
        {
            LatencyTimer active;
            lock (Sync)
                active = _active;
            active?.Dispose();
        }

        //"/dev/serial/by-id/..." and other links to the real "/dev/ttyUSBn"
        internal static string ResolveDevice(string port)
        {
            try
            {
                FileSystemInfo target = new FileInfo(port).ResolveLinkTarget(returnFinalTarget: true);
                return target?.FullName ?? port;
            }
            catch (IOException)
            {
                return port;
            }
        }

        private static int? Read(string timerPath)
        {
            try
            {
                return int.TryParse(File.ReadAllText(timerPath).Trim(), out int ms) ? ms : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        //Another process with the port open, found through /proc/<pid>/fd. Processes of other users can't be inspected
        //and are missed; the cable is normally used by the logged-in user's own programs.
        internal static int? FindOtherUser(string device, string procRoot, int ownPid)
        {
            IEnumerable<string> processes;
            try
            {
                processes = Directory.EnumerateDirectories(procRoot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }

            foreach (string processDir in processes)
            {
                if (!int.TryParse(Path.GetFileName(processDir), out int pid) || pid == ownPid)
                    continue;
                try
                {
                    foreach (string fd in Directory.EnumerateFileSystemEntries(Path.Combine(processDir, "fd")))
                        if (new FileInfo(fd).LinkTarget == device)
                            return pid;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    //Process gone, or not ours
                }
            }
            return null;
        }
    }
}
