using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace SaveManager
{
    public sealed class SaveEntry
    {
        public string Path = "", Hash = "", GameVersion = "", EngineVersion = "", SaveName = "", Error = "";
        public DateTime Time, ModifiedTime;
        public long Size;
        public double PlaySeconds = -1;
        public bool HasPreview, HasEmbeddedTime;
    }

    public static class SaveReader
    {
        private const int MiB = 1024 * 1024;
        private const int MaxArchive = 128 * MiB;
        private const int MaxPicture = 16 * MiB;
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly uint[] CrcTable = MakeCrcTable();

        public static SaveEntry Read(string path)
        {
            var result = new SaveEntry { Path = path ?? "" };
            try
            {
                result.Path = Path.GetFullPath(path);
                var info = new FileInfo(result.Path);
                result.Size = info.Length;
                result.Time = result.ModifiedTime = info.LastWriteTime;
                using var file = Open(info);
                result.Hash = Digest(file);
                var checksums = InspectDirectory(file);
                using var zip = new ZipArchive(file, ZipArchiveMode.Read);
                // log 是游戏的序列化对象。仅流式校验原始字节，从不加载或反序列化。
                var log = zip.GetEntry("log");
                if (log == null || log.Length <= 0 || log.Length > MaxArchive)
                    throw new InvalidDataException("存档数据为空或过大");
                ReadChecked(log, checksums["log"], Array.Empty<byte>());
                ReadMetadata(zip, checksums, result);
                var picture = zip.GetEntry("screenshot.png");
                if (picture != null && picture.Length >= 45 && picture.Length <= MaxPicture)
                    result.HasPreview = PngWidth(ReadChecked(picture, checksums["screenshot.png"], new byte[24])) > 0;
                VerifyCurrent(info);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                result.HasPreview = false;
                result.Error = string.IsNullOrWhiteSpace(ex.Message) ? "无法读取存档" : ex.Message;
            }
            return result;
        }

        private static FileStream Open(FileInfo info)
        {
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("已跳过链接文件");
            if (info.Length > MaxArchive) throw new InvalidDataException("存档超过 128 MB，已跳过");
            // 允许引擎用 .new 轮换同名存档，但不在原文件被写入时混读两版字节。
            var file = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            try
            {
                if (file.Length != info.Length) throw new IOException("存档正在变化，请稍后刷新");
                return file;
            }
            catch { file.Dispose(); throw; }
        }

        private static void VerifyCurrent(FileInfo initial)
        {
            var now = new FileInfo(initial.FullName);
            if (now.Length != initial.Length || now.LastWriteTimeUtc != initial.LastWriteTimeUtc ||
                (now.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("存档正在变化，请稍后刷新");
        }

        private static string Digest(Stream file)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
        }

        // Framework 的 ZipArchive 不校验 CRC。先限制目录规模，提取每个条目的 CRC，
        // 再用 ZipArchive 解压。只支持普通单卷 ZIP，绝不解包到磁盘。
        private static Dictionary<string, uint> InspectDirectory(FileStream file)
        {
            using var reader = new BinaryReader(file, Encoding.UTF8, true);
            int tailSize = (int)Math.Min(file.Length, 65535 + 22);
            file.Seek(-tailSize, SeekOrigin.End);
            byte[] tail = reader.ReadBytes(tailSize);
            int end = tail.Length - 22;
            while (end >= 0 && BitConverter.ToUInt32(tail, end) != 0x06054b50) end--;
            if (end < 0 || end + 22 + BitConverter.ToUInt16(tail, end + 20) != tail.Length)
                throw new InvalidDataException("无法识别存档，文件可能不完整");
            int count = BitConverter.ToUInt16(tail, end + 10);
            long size = BitConverter.ToUInt32(tail, end + 12);
            long start = BitConverter.ToUInt32(tail, end + 16);
            if (BitConverter.ToUInt32(tail, end + 4) != 0 || BitConverter.ToUInt16(tail, end + 8) != count ||
                count > 128 || size > 128 * 1024 || start + size != file.Length - tailSize + end)
                throw new InvalidDataException("存档的压缩目录异常");

            file.Position = start;
            var checksums = new Dictionary<string, uint>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                // 普通 ZIP 的中央目录头固定为 46 字节，其后依次是文件名、扩展字段、注释。
                var head = reader.ReadBytes(46);
                if (head.Length != 46 || file.Position > start + size || BitConverter.ToUInt32(head, 0) != 0x02014b50)
                    throw new InvalidDataException("存档的压缩目录不完整");
                int nameLength = BitConverter.ToUInt16(head, 28);
                int extraLength = BitConverter.ToUInt16(head, 30) + BitConverter.ToUInt16(head, 32);
                long compressed = BitConverter.ToUInt32(head, 20), offset = BitConverter.ToUInt32(head, 42);
                if (nameLength == 0 || file.Position + nameLength + extraLength > start + size ||
                    offset + 30 + nameLength + compressed > start || BitConverter.ToUInt16(head, 34) != 0 ||
                    (head[8] & 1) != 0 || BitConverter.ToUInt32(head, 24) == uint.MaxValue)
                    throw new InvalidDataException("存档条目超出范围或格式不受支持");
                var rawName = reader.ReadBytes(nameLength);
                string name = Encoding.UTF8.GetString(rawName);
                if (checksums.ContainsKey(name)) throw new InvalidDataException("存档中存在重复条目");
                checksums.Add(name, BitConverter.ToUInt32(head, 16));
                // 验证本地文件头与目录指向同一条目。长度可能使用 ZIP 数据描述符，
                // 所以对解压后的实际长度及校验值另行检查。
                long next = file.Position + extraLength;
                file.Position = offset;
                var local = reader.ReadBytes(30);
                if (local.Length != 30 || BitConverter.ToUInt32(local, 0) != 0x04034b50 ||
                    BitConverter.ToUInt32(local, 6) != BitConverter.ToUInt32(head, 8) ||
                    BitConverter.ToUInt16(local, 26) != nameLength ||
                    file.Position + nameLength + BitConverter.ToUInt16(local, 28) + compressed > start ||
                    !reader.ReadBytes(nameLength).SequenceEqual(rawName))
                    throw new InvalidDataException("存档条目与压缩目录不符");
                file.Position = next;
            }
            if (file.Position != start + size || !checksums.ContainsKey("log"))
                throw new InvalidDataException("缺少 Ren’Py 存档数据");
            file.Position = 0;
            return checksums;
        }

        private static uint[] MakeCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++)
                    value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
                table[i] = value;
            }
            return table;
        }

        // 仅保留调用方需要的前缀。扫描阶段只保留 PNG 文件头，不缓存整张图片。
        private static byte[] ReadChecked(ZipArchiveEntry entry, uint expected, byte[] data)
        {
            if (entry.Length > MaxArchive || data.Length > entry.Length)
                throw new InvalidDataException("存档数据长度异常");
            using var input = entry.Open();
            var scratch = entry.Length > data.Length ? new byte[32768] : null;
            int total = 0;
            uint crc = uint.MaxValue;
            while (total < entry.Length)
            {
                byte[] buffer = total < data.Length ? data : scratch;
                int offset = total < data.Length ? total : 0;
                int n = input.Read(buffer, offset, Math.Min(buffer.Length - offset, (int)entry.Length - total));
                if (n == 0) throw new InvalidDataException("存档数据提前结束");
                for (int i = offset; i < offset + n; i++)
                    crc = CrcTable[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
                total += n;
            }
            if (input.ReadByte() != -1 || ~crc != expected)
                throw new InvalidDataException("存档数据校验失败");
            return data;
        }

        private static string Text(ZipArchive zip, Dictionary<string, uint> checksums, string name, int limit)
        {
            var entry = zip.GetEntry(name);
            if (entry == null || entry.Length <= 0 || entry.Length > limit) return "";
            return Encoding.UTF8.GetString(ReadChecked(entry, checksums[name], new byte[(int)entry.Length])).TrimStart('\ufeff');
        }

        private static string Clean(object value, int limit)
        {
            string text = value is string || value is IFormattable
                ? Convert.ToString(value, CultureInfo.InvariantCulture) : "";
            int length = Math.Min(text.Length, limit);
            if (length > 0 && char.IsHighSurrogate(text[length - 1])) length--;
            return new string(text.Take(length).Select(c => char.IsControl(c) ||
                char.GetUnicodeCategory(c) == UnicodeCategory.Format ? ' ' : c).ToArray()).Trim();
        }

        private static double Number(object value)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture);
            return text?.Length <= 48 && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : -1;
        }

        private static void ReadMetadata(ZipArchive zip, Dictionary<string, uint> checksums, SaveEntry result)
        {
            // 保存名、版本与时间是可选信息。旧版或自定义 JSON 不可读时采用独立文本与文件时间。
            string text = Text(zip, checksums, "json", MiB);
            if (text.Length > 0)
            {
                try
                {
                    var parser = new JavaScriptSerializer { RecursionLimit = 32, MaxJsonLength = MiB };
                    if (parser.DeserializeObject(text) is IDictionary<string, object> data)
                    {
                        if (data.TryGetValue("_save_name", out var name)) result.SaveName = Clean(name, 256);
                        if (data.TryGetValue("_version", out var version)) result.GameVersion = Clean(version, 96);
                        if (data.TryGetValue("_renpy_version", out var engine))
                            result.EngineVersion = engine is object[] parts
                                ? string.Join(".", parts.Take(6).Select(x => Clean(x, 16))) : Clean(engine, 96);
                        if (data.TryGetValue("_game_runtime", out var runtime))
                        {
                            double seconds = Number(runtime);
                            if (seconds >= 0 && seconds < 1e10) result.PlaySeconds = seconds;
                        }
                        if (data.TryGetValue("_ctime", out var timestamp))
                        {
                            double seconds = Number(timestamp);
                            if (seconds > 0 && seconds < 253402214400)
                            {
                                result.Time = Epoch.AddSeconds(seconds).ToLocalTime();
                                result.HasEmbeddedTime = true;
                            }
                        }
                    }
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException)) { }
            }
            if (result.SaveName.Length == 0)
                result.SaveName = Clean(Text(zip, checksums, "extra_info", 16384), 256);
            if (result.EngineVersion.Length == 0)
                result.EngineVersion = Clean(Text(zip, checksums, "renpy_version", 1024), 96).Replace("Ren'Py ", "");
        }

        private static int PngWidth(byte[] image)
        {
            // 先检查 PNG 签名及 IHDR，再向 WPF 解码器传递尺寸受限的图片。
            if (image == null || image.Length < 24 ||
                BitConverter.ToUInt64(image, 0) != 0x0a1a0a0d474e5089UL ||
                BitConverter.ToUInt64(image, 8) != 0x524448490d000000UL) return 0;
            int width = System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(image, 16));
            int height = System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(image, 20));
            return width > 0 && height > 0 && width <= 4096 && height <= 4096 && width * height <= 8388608 ? width : 0;
        }

        // BitmapImage 会保留 StreamSource 引用。OnLoad 完成后释放原始 PNG 缓冲区，
        // 避免图库长期同时持有原文件数据和缩略图。
        private sealed class PreviewBuffer : MemoryStream
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing && CanWrite) { SetLength(0); Capacity = 0; }
                base.Dispose(disposing);
            }
        }

        public static BitmapSource Preview(string path, int maxWidth, string expectedHash = null)
        {
            if (maxWidth <= 0) return null;
            try
            {
                using var stream = new PreviewBuffer();
                int width;
                var info = new FileInfo(path);
                using (var file = Open(info))
                {
                    // 预览是异步的，槽位名相同并不能表明仍是扫描时的那份存档。
                    if (expectedHash != null && !StringComparer.OrdinalIgnoreCase.Equals(expectedHash, Digest(file)))
                        return null;
                    var checksums = InspectDirectory(file);
                    using var zip = new ZipArchive(file, ZipArchiveMode.Read);
                    var picture = zip.GetEntry("screenshot.png");
                    if (picture == null || picture.Length < 45 || picture.Length > MaxPicture) return null;
                    stream.Capacity = (int)picture.Length;
                    stream.SetLength(picture.Length);
                    width = PngWidth(ReadChecked(picture, checksums["screenshot.png"], stream.GetBuffer()));
                }
                if (width == 0) return null;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                image.DecodePixelWidth = Math.Min(width, maxWidth);
                image.StreamSource = stream;
                image.EndInit();
                VerifyCurrent(info);
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) { return null; }
        }
    }
}
