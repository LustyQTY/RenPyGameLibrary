using System;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace SaveManager
{
    internal static class GameIcon
    {
        const int Size = 64;
        const int MiB = 1024 * 1024;
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint PrivateExtractIconsW(string path, int index, int width, int height,
            out IntPtr icon, IntPtr id, uint count, uint flags);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);

        static bool Plain(FileSystemInfo item) =>
            item.Exists && (item.Attributes & FileAttributes.ReparsePoint) == 0;

        internal static BitmapSource Read(string exePath, string gameRoot)
        {
            if (string.IsNullOrWhiteSpace(gameRoot)) return null;
            try
            {
                string path = Path.GetFullPath(gameRoot);
                if (path.StartsWith(@"\\", StringComparison.Ordinal)) return null;
                var root = new DirectoryInfo(path.Length > 3 ? path.TrimEnd('\\') : path);
                for (var dir = root; dir != null; dir = dir.Parent)
                    if (!Plain(dir)) return null;

                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    var icon = Try(() => Embedded(root, new FileInfo(exePath)));
                    if (icon != null) return icon;
                }
                var game = new DirectoryInfo(Path.Combine(root.FullName, "game"));
                if (!Plain(game)) return null;
                var gui = new DirectoryInfo(Path.Combine(game.FullName, "gui"));
                foreach (var folder in new[] { gui, game })
                {
                    if (!Plain(folder)) continue;
                    foreach (var name in new[] { "window_icon.png", "icon.png" })
                    {
                        var icon = Try(() => Picture(new FileInfo(Path.Combine(folder.FullName, name))));
                        if (icon != null) return icon;
                    }
                }
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) { }
            return null;
        }

        // An unreadable launcher should not prevent a valid window icon from being used.
        static BitmapSource Try(Func<BitmapSource> read)
        {
            try { return read(); }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) { return null; }
        }

        static BitmapSource Embedded(DirectoryInfo root, FileInfo file)
        {
            if (!string.Equals(file.DirectoryName, root.FullName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(file.Extension, ".exe", StringComparison.OrdinalIgnoreCase) ||
                !Plain(file)) return null;
            using var stream = file.OpenRead();
            if (stream.Length < 128 || stream.Length > 64 * MiB || stream.ReadByte() != 'M' ||
                stream.ReadByte() != 'Z') return null;
            // Ask USER32 for the embedded resource only. No Shell handlers or game code.
            IntPtr handle = IntPtr.Zero;
            try
            {
                if (PrivateExtractIconsW(file.FullName, 0, Size, Size, out handle, IntPtr.Zero, 1, 0) != 1 ||
                    handle == IntPtr.Zero) return null;
                var image = Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
            finally
            {
                if (handle != IntPtr.Zero) DestroyIcon(handle);
            }
        }

        static BitmapSource Picture(FileInfo file)
        {
            if (!Plain(file)) return null;
            using var stream = file.OpenRead();
            if (stream.Length < 45 || stream.Length > 4 * MiB) return null;
            using var header = new BinaryReader(stream);
            if (header.ReadUInt64() != 0x0a1a0a0d474e5089UL || header.ReadUInt64() != 0x524448490d000000UL)
                return null;
            int w = IPAddress.NetworkToHostOrder(header.ReadInt32());
            int h = IPAddress.NetworkToHostOrder(header.ReadInt32());
            if (w < 1 || w > 2048 || h < 1 || h > 2048) return null;
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (w >= h) image.DecodePixelWidth = Math.Min(Size, w);
            else image.DecodePixelHeight = Math.Min(Size, h);
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
    }
}
