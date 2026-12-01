using System;
using System.Text;
using Avalonia;

namespace MS45_Flasher
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // EdiabasLib uses code page 1252, which modern .NET only provides via CodePagesEncodingProvider
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .LogToTrace();
    }
}
