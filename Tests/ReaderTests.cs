using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SaveManager
{
    static class ReaderTests
    {
        static void Assert(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Reader: " + name);
        }

        static byte[] Picture()
        {
            var bitmap = BitmapSource.Create(32, 16, 96, 96, PixelFormats.Bgr24, null, new byte[32 * 16 * 3], 96);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var ms = new MemoryStream();
            png.Save(ms);
            return ms.ToArray();
        }

        static void Write(ZipArchive zip, string name, byte[] data)
        {
            using var output = zip.CreateEntry(name).Open();
            output.Write(data, 0, data.Length);
        }

        static void Create(string path, string json = null, byte[] image = null, int logCopies = 1)
        {
            using var stream = new FileStream(path, FileMode.CreateNew);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
            if (image != null) Write(zip, "screenshot.png", image);
            Write(zip, "extra_info", Encoding.UTF8.GetBytes("旧存档"));
            if (json != null) Write(zip, "json", Encoding.UTF8.GetBytes(json));
            Write(zip, "renpy_version", Encoding.ASCII.GetBytes("Ren'Py 7.4.11.2266"));
            for (int i = 0; i < logCopies; i++)
                Write(zip, "log", Encoding.UTF8.GetBytes("opaque test bytes"));
        }

        public static void Run(string tempRoot)
        {
            string a = Path.Combine(tempRoot, "1-1-LT1.save");
            Create(a, @"{""_save_name"":""公园"",""_version"":""1.2.0"",""_ctime"":1700000000.125,
                         ""_game_runtime"":123.4,""_renpy_version"":[8,3,7,25031702]}", Picture());
            var entry = SaveReader.Read(a);
            Assert(entry.Error == "" && entry.HasPreview, "8.x " + entry.Error);
            Assert(entry.Path == a && entry.Size == new FileInfo(a).Length, "file identity");
            using (var sha = SHA256.Create())
                Assert(entry.Hash == BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(a))).Replace("-", ""), "hash");
            Assert(entry.SaveName == "公园" && entry.GameVersion == "1.2.0" && entry.EngineVersion == "8.3.7.25031702", "metadata");
            Assert(entry.HasEmbeddedTime && entry.Time == DateTimeOffset.FromUnixTimeMilliseconds(1700000000125).LocalDateTime, "embedded time");
            Assert(entry.PlaySeconds == 123.4, "runtime");
            var thumb = Task.Run(() => SaveReader.Preview(a, 16, entry.Hash)).Result;
            Assert(thumb != null && thumb.IsFrozen && thumb.PixelWidth == 16 && thumb.PixelHeight == 8, "thumbnail");
            thumb.CopyPixels(new byte[16 * 8 * 4], 16 * 4, 0);
            Assert(((BitmapImage)thumb).StreamSource is MemoryStream buffer && (buffer.GetBuffer()?.Length ?? 0) == 0,
                "PNG buffer released");
            Assert(SaveReader.Preview(a, 240).PixelWidth == 32, "native width");
            Assert(SaveReader.Preview(a, 16, entry.Hash.ToLowerInvariant()) != null, "case-insensitive hash");
            Assert(SaveReader.Preview(a, 0) == null && SaveReader.Preview(a, 16, "") == null, "bad preview request");
            CheckReplacement(tempRoot, entry);
            CheckArchiveBounds(tempRoot, a);

            string b = Path.Combine(tempRoot, "auto-2-LT1.save");
            Create(b, @"{""_version"":""Chapter_3""}");
            var old = SaveReader.Read(b);
            Assert(old.Error == "" && old.SaveName == "旧存档" && old.EngineVersion == "7.4.11.2266", "7.x fallback");
            Assert(old.GameVersion == "Chapter_3" && !old.HasEmbeddedTime && old.Time == File.GetLastWriteTime(b), "file time");
            Assert(old.PlaySeconds == -1 && !old.HasPreview && SaveReader.Preview(b, 320) == null, "no image");

            string bad = Path.Combine(tempRoot, "invalid.save");
            Assert(SaveReader.Read(bad).Error.Length > 0, "missing file");
            File.WriteAllText(bad, "not a zip");
            Assert(SaveReader.Read(bad).Error.Length > 0 && SaveReader.Preview(bad, 100) == null, "invalid archive");
            string missing = Path.Combine(tempRoot, "missing.save");
            Create(missing, logCopies: 0);
            Assert(SaveReader.Read(missing).Error.Length > 0, "no log");
            string duplicate = Path.Combine(tempRoot, "duplicate.save");
            Create(duplicate, logCopies: 2);
            Assert(SaveReader.Read(duplicate).Error.Length > 0, "duplicate log");
            string malformed = Path.Combine(tempRoot, "optional.save");
            byte[] huge = Picture();
            huge[16] = 127;
            Create(malformed, "{bad", huge);
            var fallback = SaveReader.Read(malformed);
            Assert(fallback.Error == "" && fallback.SaveName == "旧存档" && !fallback.HasPreview &&
                SaveReader.Preview(malformed, 1024) == null, "invalid optional data");

            string oversized = Path.Combine(tempRoot, "large-metadata.save");
            Create(oversized, @"{""_save_name"":""skip""}" + new string(' ', 1024 * 1024));
            var safe = SaveReader.Read(oversized);
            Assert(safe.Error == "" && safe.SaveName == "旧存档", "bounded optional metadata");
            string strange = Path.Combine(tempRoot, "strange.save");
            Create(strange, @"{""_ctime"":""NaN"", ""_game_runtime"":-5, ""_save_name"":""a\u202eb\nc""}");
            var clean = SaveReader.Read(strange);
            Assert(!clean.HasEmbeddedTime && clean.PlaySeconds == -1 && clean.SaveName == "a b c", "invalid optional fields");

            byte[] bytes = File.ReadAllBytes(b);
            // 最后一条目录记录为 log，改动其 CRC。
            int last = bytes.Length - 22 - 46 - 3;
            Assert(BitConverter.ToUInt32(bytes, last) == 0x02014b50, "test layout");
            bytes[last + 16] ^= 1;
            string corrupt = Path.Combine(tempRoot, "corrupt.save");
            File.WriteAllBytes(corrupt, bytes);
            Assert(SaveReader.Read(corrupt).Error.Length > 0, "corrupt log");
        }

        static void CheckReplacement(string root, SaveEntry scanned)
        {
            // 模拟自动存档轮换，刻意保留同一路径、长度、文件时间和图片，只修改 ZIP 内时间。
            string temp = Path.Combine(root, "rotating.new");
            byte[] data = File.ReadAllBytes(scanned.Path);
            int first = BitConverter.ToInt32(data, data.Length - 6);
            data[10] ^= 2;
            data[first + 12] ^= 2;
            File.WriteAllBytes(temp, data);
            File.Replace(temp, scanned.Path, null);
            File.SetLastWriteTime(scanned.Path, scanned.ModifiedTime);
            var current = SaveReader.Read(scanned.Path);
            Assert(current.Error == "" && current.Hash != scanned.Hash && current.Size == scanned.Size &&
                current.ModifiedTime == scanned.ModifiedTime, "same-size replacement");
            Assert(SaveReader.Preview(scanned.Path, 16, scanned.Hash) == null, "reject stale preview");
            Assert(SaveReader.Preview(scanned.Path, 16, current.Hash) != null, "refreshed preview");
            using (var writer = new FileStream(scanned.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                Assert(SaveReader.Read(scanned.Path).Error.Length > 0 &&
                    SaveReader.Preview(scanned.Path, 16, current.Hash) == null, "active in-place writer");
        }

        static void CheckArchiveBounds(string root, string path)
        {
            byte[] original = File.ReadAllBytes(path);
            int end = original.Length - 22, first = BitConverter.ToInt32(original, end + 16);
            int last = end - 46 - 3; // log
            void Invalid(string test, int offset, byte change, bool checkPreview = true)
            {
                string copy = Path.Combine(root, test + ".save");
                byte[] altered = (byte[])original.Clone();
                altered[offset] ^= change;
                File.WriteAllBytes(copy, altered);
                Assert(SaveReader.Read(copy).Error.Length > 0, test);
                if (checkPreview) Assert(SaveReader.Preview(copy, 32) == null, test + " preview");
            }
            Invalid("spanned", end + 4, 1);
            Invalid("mismatched-count", end + 8, 1);
            Invalid("outside-archive", first + 45, 128);
            Invalid("wrong-local-entry", 30, 1);
            Invalid("bad-local-extra-length", 29, 128);
            Invalid("encrypted-entry", first + 8, 1);
            Invalid("bad-image-crc", first + 16, 1);
            Invalid("oversized-log", last + 27, 8, false);
            Invalid("short-log", last + 24, 1, false);
        }
    }
}
