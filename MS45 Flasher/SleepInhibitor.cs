using System;
using System.Diagnostics;

namespace MS45_Flasher
{
    // Linux replacement for Win32 SetThreadExecutionState: holds a systemd-logind
    // idle/sleep inhibitor lock for as long as this object is alive.
    internal sealed class SleepInhibitor : IDisposable
    {
        private Process _process;

        private SleepInhibitor(Process process)
        {
            _process = process;
        }

        public bool IsActive => _process != null;

        public static SleepInhibitor Acquire(string why)
        {
            try
            {
                var psi = new ProcessStartInfo("systemd-inhibit")
                {
                    UseShellExecute = false,
                    RedirectStandardInput = true, // `cat` blocks on stdin until we kill it
                };
                psi.ArgumentList.Add("--what=idle:sleep:handle-lid-switch");
                psi.ArgumentList.Add("--who=MS45 Flasher");
                psi.ArgumentList.Add("--why=" + why);
                psi.ArgumentList.Add("--mode=block");
                psi.ArgumentList.Add("cat");
                Process process = Process.Start(psi);
                //If the lock was refused (no polkit permission, no logind) systemd-inhibit exits straight away
                if (process != null && process.WaitForExit(300))
                {
                    process.Dispose();
                    process = null;
                }
                return new SleepInhibitor(process);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Could not inhibit sleep: " + ex.Message);
                return new SleepInhibitor(null);
            }
        }

        public void Dispose()
        {
            if (_process == null)
                return;
            try
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Could not release sleep inhibitor: " + ex.Message);
            }
            _process.Dispose();
            _process = null;
        }
    }
}
