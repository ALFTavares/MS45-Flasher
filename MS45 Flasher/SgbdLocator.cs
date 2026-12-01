using System;
using System.Collections.Generic;
using System.IO;

namespace MS45_Flasher
{
    //Finds the EDIABAS SGBD folder (the one holding D_MOTOR.GRP / MS450DS0.prg) without asking the user.
    internal static class SgbdLocator
    {
        //The configured folder if it exists; otherwise the first ediabas/Ecu folder in the working directory, the app's
        //directory or any of their parents (the project keeps its gitignored copy there). If none exists the configured
        //folder is returned unchanged, so the "SGBD not found" error names the folder the user set.
        public static string ResolveEcuPath(string configured, IEnumerable<string> searchDirs = null)
        {
            if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
                return configured;
            foreach (string dir in searchDirs ?? DefaultDirs())
                if (Directory.Exists(dir))
                    return dir;
            return configured;
        }

        //ediabas/Ecu candidates, nearest first
        public static IEnumerable<string> DefaultDirs()
        {
            HashSet<string> seen = new HashSet<string>();
            foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            {
                for (DirectoryInfo dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    string candidate = Path.Combine(dir.FullName, "ediabas", "Ecu");
                    if (seen.Add(candidate))
                        yield return candidate;
                }
            }
        }
    }
}
