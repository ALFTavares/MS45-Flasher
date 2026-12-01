using System;
using System.Configuration;
using System.Reflection;


namespace MS45_Flasher
{
    public class Global //I know global variables are supposed to be bad, but I'm not a good enough programmer to get around them 
    {
        public static string Title = SetTitle();
        //Identity and loaded files live in the session (unit tested); these forward to it so the rest of the app is unchanged
        internal static FlashSession Session = new FlashSession();
        public static string VIN { get => Session.VIN; set => Session.VIN = value; }
        public static string HW_Ref { get => Session.HwRef; set => Session.HwRef = value; }
        public static string SW_Ref { get => Session.SwRef; set => Session.SwRef = value; }
        public static string diagProtocol { get => Session.DiagProtocol; set => Session.DiagProtocol = value; }
        public static string sgbd = ConfigurationManager.AppSettings["defaultSGBD"];
        //Falls back to the project's ediabas/Ecu folder when the configured one doesn't exist
        public static string ecuPath = SgbdLocator.ResolveEcuPath(ExpandHome(ConfigurationManager.AppSettings["ecuPath"]));
        public static string Port = ConfigurationManager.AppSettings["Port"];
        //I'd also like to add the ability to use a bluetooth interface
        public static byte[] openedFlash { get => Session.OpenedFlash; set => Session.OpenedFlash = value; }
        public static byte[] openedMPC { get => Session.OpenedMpc; set => Session.OpenedMpc = value; }
        //Identity of the DME that openedFlash/openedMPC were match-checked against when loaded (null = nothing loaded).
        public static string filesCheckedFor { get => Session.FilesCheckedFor; set => Session.FilesCheckedFor = value; }

        //null when the DME hasn't been fully identified
        public static string CurrentIdentity() => Session.CurrentIdentity();

        internal static string ExpandHome(string path) //Allow "~/..." in the .config file
        {
            if (path != null && (path == "~" || path.StartsWith("~/")))
                return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path.Substring(1);
            return path;
        }

        private static string SetTitle()
        {
            // ClickOnce's ApplicationDeployment (System.Deployment) doesn't exist on modern .NET
            Version version = Assembly.GetExecutingAssembly().GetName().Version;
            return "MS45 Flasher " + version;
        }
    }

}
