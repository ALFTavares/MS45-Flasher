using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace MS45_Flasher
{
    // Replacements for WPF's MessageBox and Win32 file dialogs
    internal static class Dialogs
    {
        public static readonly FilePickerFileType[] BinaryFileTypes =
        {
            new FilePickerFileType("Binary") { Patterns = new[] { "*.bin" } },
            new FilePickerFileType("Original File") { Patterns = new[] { "*.ori" } },
            new FilePickerFileType("All Files") { Patterns = new[] { "*" } },
        };

        public static readonly FilePickerFileType[] SgbdFileTypes =
        {
            new FilePickerFileType("SGBD File") { Patterns = new[] { "*.prg", "*.PRG" } },
        };

        public static async Task<string> OpenFileAsync(Window owner, string initialDirectory, IReadOnlyList<FilePickerFileType> filters)
        {
            var options = new FilePickerOpenOptions
            {
                AllowMultiple = false,
                FileTypeFilter = filters,
                SuggestedStartLocation = await TryGetFolder(owner, initialDirectory),
            };
            var files = await owner.StorageProvider.OpenFilePickerAsync(options);
            return files.FirstOrDefault()?.TryGetLocalPath();
        }

        public static async Task<string> SaveFileAsync(Window owner, string initialDirectory, string suggestedName, IReadOnlyList<FilePickerFileType> filters)
        {
            var options = new FilePickerSaveOptions
            {
                SuggestedFileName = suggestedName,
                DefaultExtension = "bin",
                FileTypeChoices = filters,
                SuggestedStartLocation = await TryGetFolder(owner, initialDirectory),
            };
            var file = await owner.StorageProvider.SaveFilePickerAsync(options);
            return file?.TryGetLocalPath();
        }

        public static Task<bool> ConfirmAsync(Window owner, string title, string message) =>
            ShowAsync(owner, title, message, yesNo: true);

        public static Task ShowMessageAsync(Window owner, string title, string message) =>
            ShowAsync(owner, title, message, yesNo: false);

        private static async Task<IStorageFolder> TryGetFolder(Window owner, string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            try
            {
                return await owner.StorageProvider.TryGetFolderFromPathAsync(path);
            }
            catch
            {
                return null;
            }
        }

        private static async Task<bool> ShowAsync(Window owner, string title, string message, bool yesNo)
        {
            var dialog = new Window
            {
                Title = title,
                SizeToContent = SizeToContent.WidthAndHeight,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                MinWidth = 300,
            };

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
            };

            if (yesNo)
            {
                var yes = new Button { Content = "Yes", MinWidth = 70 };
                var no = new Button { Content = "No", MinWidth = 70, IsDefault = true, IsCancel = true }; // "No" is the safe default
                yes.Click += (_, _) => dialog.Close(true);
                no.Click += (_, _) => dialog.Close(false);
                buttons.Children.Add(yes);
                buttons.Children.Add(no);
            }
            else
            {
                var ok = new Button { Content = "OK", MinWidth = 70, IsDefault = true, IsCancel = true };
                ok.Click += (_, _) => dialog.Close(true);
                buttons.Children.Add(ok);
            }

            dialog.Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(16),
                Spacing = 16,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 420 },
                    buttons,
                },
            };

            // Closing via the window manager returns default(bool) == false, i.e. "No"
            return await dialog.ShowDialog<bool>(owner);
        }
    }
}
