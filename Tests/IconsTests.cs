using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SaveManager
{
    static class IconsTests
    {
        static void Check(bool result, string what)
        {
            if (!result) throw new Exception(what);
        }

        static byte[] Pixels(BitmapSource image)
        {
            var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var data = new byte[image.PixelWidth * image.PixelHeight * 4];
            converted.CopyPixels(data, image.PixelWidth * 4, 0);
            return data;
        }

        public static void Run(string root)
        {
            var game = Directory.CreateDirectory(Path.Combine(root, "图标 游戏")).FullName;
            var gui = Directory.CreateDirectory(Path.Combine(game, @"game\gui")).FullName;
            var exe = Path.Combine(game, "作品.exe");
            var test = typeof(IconsTests).Assembly.Location;
            Check(GameIcon.Read(null, null) == null && GameIcon.Read(exe, game) == null, "missing");
            Check(GameIcon.Read(test, game) == null, "outside installation");
            File.Copy(test, exe);
            var image = Task.Run(() => GameIcon.Read(exe, game)).GetAwaiter().GetResult();
            Check(image != null && image.IsFrozen && image.PixelWidth == 64 && image.PixelHeight == 64, "EXE icon");
            Check(Pixels(image).Where((_, i) => i % 4 == 3).Any(a => a != 0), "visible pixels");
            // Replacing a tested file with an invalid one must be possible after its icon has loaded.
            File.WriteAllBytes(exe, new byte[] { 0, 1, 2 });
            Check(GameIcon.Read(exe, game) == null, "invalid EXE");
            var path = Path.Combine(gui, "window_icon.png");
            var png = new PngBitmapEncoder();
            var pixels = Enumerable.Repeat(0x8000ff00u, 128 * 256).ToArray();
            png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(128, 256, 96, 96,
                PixelFormats.Bgra32, null, pixels, 128 * 4)));
            using (var output = File.Create(path)) png.Save(output);
            image = Task.Run(() => GameIcon.Read(exe, game)).GetAwaiter().GetResult();
            Check(image != null && image.IsFrozen && image.PixelWidth == 32 && image.PixelHeight == 64, "PNG fallback");
            Check(Pixels(image)[3] == 128, "PNG transparency");
            var original = File.ReadAllBytes(path);
            var oversized = (byte[])original.Clone();
            oversized[16] = 1;
            File.WriteAllBytes(path, oversized);
            Check(GameIcon.Read(null, game) == null, "large PNG dimensions");
            File.WriteAllBytes(path, original.Take(54).ToArray());
            Check(GameIcon.Read(null, game) == null, "broken PNG");
            File.WriteAllBytes(Path.Combine(gui, "icon.png"), original);
            Check(GameIcon.Read(null, game)?.PixelHeight == 64, "secondary PNG");
            File.Copy(test, exe, true);
            Check(GameIcon.Read(exe, game)?.PixelWidth == 64, "prefer EXE");
            Console.WriteLine("EXE, PNG, invalid images, bounds, file handles and worker thread passed.");

            if (Environment.GetEnvironmentVariable("CHECK_LOCAL_SAVES") != "1") return;
            var app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RenPy");
            var locations = Discovery.Find(app, Discovery.DefaultRoots(Environment.CurrentDirectory), false,
                CancellationToken.None, null, Array.Empty<string>());
            foreach (var loc in locations.Where(x => x.GameRoot != null))
            {
                foreach (string candidate in loc.Launchers.DefaultIfEmpty())
                {
                    var icon = GameIcon.Read(candidate, loc.GameRoot);
                    string status = icon == null ? "none" : $"{icon.PixelWidth}x{icon.PixelHeight}, " +
                        Pixels(icon).Where((_, i) => i % 4 == 3).Count(a => a != 0) + " visible pixels";
                    Console.WriteLine($"Read-only: {Path.GetFileName(candidate) ?? loc.GameTitle} | {status}");
                }
            }
        }
    }
}
