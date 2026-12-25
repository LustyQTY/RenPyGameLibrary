using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SaveManager
{
    // Synthetic data for layout tests only. No game files, user saves or external assets.
    static class Fixtures
    {
        public static List<Game> Create(string tempRoot)
        {
            string appRoot = Path.Combine(tempRoot, @"AppData\Roaming\RenPy");
            var roots = new[] { Path.Combine(tempRoot, "Games") };
            string[] titles = { "云海来信", "Beyond the Tide", "白昼尽头", "Nightfall Archive" };
            string[] slots = { "1-6", "auto-1", "quick-1", "1-5", "1-4", "auto-2", "1-3", "quick-2", "1-2", "auto-3", "1-1", "auto-4" };
            var latest = new DateTimeOffset(2026, 12, 19, 20, 48, 0, TimeSpan.FromHours(8));
            for (int g = 0; g < titles.Length; g++)
            {
                string id = titles[g] + "-" + (1787412880 + g);
                string app = Directory.CreateDirectory(Path.Combine(appRoot, id)).FullName;
                string local = Path.Combine(roots[0], titles[g] + "-1.3.0-pc", "game");
                if (g < 2)
                {
                    Directory.CreateDirectory(Path.Combine(local, "saves"));
                    File.WriteAllText(Path.Combine(local, "options.rpy"),
                        $"define config.name = \"{titles[g]}\"\ndefine config.save_directory = \"{id}\"\n");
                }
                for (int i = 0; i < new[] { 12, 7, 4, 3 }[g]; i++)
                {
                    string name = slots[i] + "-LT1.save";
                    string left = Path.Combine(app, name), right = Path.Combine(local, "saves", name);
                    var time = latest.AddDays(-g * 3).AddMinutes(-i * 23);
                    int seed = g * 20 + i;
                    if (g == 0 && (i == 3 || i == 8)) { Write(right, time, seed); continue; }
                    Write(left, time, seed);
                    if (g >= 2 || (g == 0 && (i == 2 || i == 6))) continue;
                    if (g == 0 && (i == 0 || i == 4))
                        Write(right, time.AddMinutes(i == 0 ? -53 : 11), seed + 13);
                    else File.Copy(left, right);
                }
            }
            var locations = Discovery.Find(appRoot, roots, false, CancellationToken.None, null);
            return Library.Read(locations, appRoot, CancellationToken.None, null);
        }

        static void Write(string path, DateTimeOffset time, int seed)
        {
            var meta = new JavaScriptSerializer().Serialize(new {
                _save_name = new[] { "山谷的回声", "暮色降临", "湖畔的约定", "启程" }[seed % 4],
                _ctime = time.ToUnixTimeSeconds(), _game_runtime = 14790 - seed * 112,
                _version = seed == 13 ? "1.2.0" : "1.3.0", _renpy_version = new[] { 8, 3, 7, 25031702 }
            });
            using (var zip = new ZipArchive(new FileStream(path, FileMode.CreateNew), ZipArchiveMode.Create))
            {
                void Put(string key, byte[] data)
                {
                    var entry = zip.CreateEntry(key);
                    entry.LastWriteTime = time;
                    using var dest = entry.Open();
                    dest.Write(data, 0, data.Length);
                }
                Put("screenshot.png", Landscape(seed));
                Put("json", Encoding.UTF8.GetBytes(meta));
                Put("log", Encoding.UTF8.GetBytes("test fixture " + seed));
            }
            File.SetLastWriteTimeUtc(path, time.UtcDateTime);
        }

        internal static void WindowIcon(string gameRoot, int seed)
        {
            string folder = Directory.CreateDirectory(Path.Combine(gameRoot,@"game\gui")).FullName;
            using var source = new MemoryStream(Landscape(seed));
            var frame = BitmapFrame.Create(source,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            var icon = new DrawingVisual();
            using (var d = icon.RenderOpen())
            {
                var brush = new ImageBrush(frame) { Stretch = Stretch.UniformToFill };
                d.DrawRoundedRectangle(brush,null,new Rect(0,0,128,128),28,28);
            }
            var image = new RenderTargetBitmap(128,128,96,96,PixelFormats.Pbgra32);
            image.Render(icon);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(Path.Combine(folder,"window_icon.png"));
            encoder.Save(stream);
        }

        static byte[] Landscape(int seed)
        {
            var random = new Random(1345 + seed * 17);
            var palette = new[] {
                "5D5596 FFA17B FFE59D 402B55", "101838 555BA4 E1A8CD 111732",
                "166E90 7CD2D7 FFF0CB 103A4C", "754882 E8757D FFDCA7 442944",
                "273973 8187D5 F1CAD8 212A51", "247B88 9FCEAF FFE5A5 103B44"
            }[seed % 6].Split(' ');
            Color Tone(int k) => (Color)ColorConverter.ConvertFromString("#" + palette[k]);
            var dark = new SolidColorBrush(Tone(3));
            var visual = new DrawingVisual();
            using (var d = visual.RenderOpen())
            {
                void Shape(List<Point> p)
                {
                    var geo = new StreamGeometry();
                    using (var c = geo.Open()) { c.BeginFigure(p[0], true, true); c.PolyLineTo(p, false, false); }
                    d.DrawGeometry(dark, null, geo);
                }
                int x = random.Next(120, 360), y = random.Next(59, 104);
                var sky = new LinearGradientBrush(Tone(0), Tone(2), 90);
                sky.GradientStops.Add(new GradientStop(Tone(1), .62));
                d.DrawRectangle(sky, null, new Rect(0, 0, 480, 176));
                for (int j = 0; j < 72; j++)
                    d.DrawEllipse(Brushes.AliceBlue, null, new Point(random.Next(480), random.Next(83)), .7, .7);
                d.DrawEllipse(new RadialGradientBrush(Colors.LightYellow, Colors.Transparent), null, new Point(x, y), 79, 79);
                d.DrawEllipse(Brushes.LightYellow, null, new Point(x, y), 23, 23);
                for (int layer = 0; layer < 3; layer++)
                {
                    var ridge = new List<Point> { new Point(0, 176) };
                    for (int j = 0; j <= 480; j += 5)
                        ridge.Add(new Point(j, 132 + layer * 17 - Math.Abs(x - j) * .23 +
                            13 * Math.Sin(j * .039 + seed + layer * 3) + random.Next(-5, 5)));
                    ridge.Add(new Point(480, 176));
                    d.PushOpacity(.26 + layer * .24); Shape(ridge); d.Pop();
                }
                d.DrawRectangle(new LinearGradientBrush(Tone(2), Tone(0), 90), null, new Rect(0, 176, 480, 94));
                for (int j = 0; j < 120; j++)
                    d.DrawRectangle(Brushes.Cornsilk, null, new Rect(x + random.Next(-35, 24), random.Next(176, 270), random.Next(3, 25), 1));
                for (int j = 0; j < 480; j += 7)
                {
                    double b = 287 - Math.Pow(Math.Abs(j - 240) / 240.0, 2) * 76;
                    double h = random.Next(14, 93) * Math.Abs(j - 240) / 240.0;
                    d.DrawRectangle(dark, null, new Rect(j, b, 8, 90));
                    for (int k = 1; k <= 3; k++)
                        Shape(new List<Point> { new Point(j, b - h + (k - 1) * h / 4),
                            new Point(j + k * h / 15, b - h / 2 + k * h / 5), new Point(j - k * h / 15, b - h / 2 + k * h / 5) });
                }
            }
            var image = new RenderTargetBitmap(480, 270, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var buf = new MemoryStream();
            encoder.Save(buf);
            return buf.ToArray();
        }
    }
}
