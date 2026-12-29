using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace SaveManager
{
    // A snapshot records two separate inventories. Conflicting files are never merged.
    public sealed class Snapshot
    {
        public string Id, Game, Label;
        public bool Favorite;
        public long UtcTicks;
        public List<SnapshotPart> Parts = new List<SnapshotPart>();
        [ScriptIgnore] public string Problem;
        [ScriptIgnore] public bool Removed;
        [ScriptIgnore] public DateTime? RemovedAt;
        [ScriptIgnore] internal string Revision;
        [ScriptIgnore] public bool Generated => Parts.Any(p=>p.Generated);
        [ScriptIgnore] public DateTime LocalTime => new DateTime(UtcTicks,DateTimeKind.Utc).ToLocalTime();
    }

    public sealed class SnapshotPart
    {
        public string Side, OriginalPath, Title, Version, SaveId, Cover;
        public bool Generated;
        public string[] GalleryFields;
        public bool LocalOnly, CustomPath;
        public string GameRoot;
        public Dictionary<string,string> Files = new Dictionary<string,string>(Library.IgnoreCase);
    }

    public sealed partial class SnapshotStore
    {
        readonly string root;
        const int MaxIndex = 8 * 1024 * 1024;
        static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = MaxIndex, RecursionLimit = 12 };

        public SnapshotStore(string path) { root = Path.GetFullPath(path); }

        static void NoLinks(string path)
        {
            for (var p = path; p != null; p = Path.GetDirectoryName(p))
            {
                try
                {
                    if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("快照不能通过链接目录或链接文件读写。" + p);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        static void CheckName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !Library.IgnoreCase.Equals(Path.GetExtension(name), ".save") ||
                System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)\.", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new InvalidDataException("快照包含无效的存档文件名。");
        }

        public string Folder(string id, string side = null, bool removed = false)
        {
            if (id?.Length != 32 || !Guid.TryParseExact(id,"N",out _) || (side != null && side != "A" && side != "B"))
                throw new InvalidDataException("快照编号或目录无效。");
            string dir = Path.Combine(removed ? RemovedRoot : root,id);
            if (side != null) dir = Path.Combine(dir,side);
            NoLinks(dir);
            return dir;
        }

        static void CheckEntry(SaveEntry entry, string hash)
        {
            if (!string.IsNullOrEmpty(entry.Error) || string.IsNullOrEmpty(hash) || !Library.IgnoreCase.Equals(entry.Hash,hash))
                throw new IOException("存档内容发生变化或无法验证，请重新检查。" + Environment.NewLine + entry.Path);
        }

        static void Copy(SaveEntry entry, string target)
        {
            NoLinks(entry.Path);
            NoLinks(target);
            using (var from = new FileStream(entry.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (from.Length != entry.Size) throw new IOException("存档大小已变化，请刷新后重试。" + entry.Path);
                from.CopyTo(to);
                to.Flush(true);
            }
            File.SetLastWriteTime(target, entry.ModifiedTime);
            CheckEntry(SaveReader.Read(target),entry.Hash);
        }

        static void VerifyInventory(Shelf shelf)
        {
            NoLinks(shelf.Path);
            var current = Directory.Exists(shelf.Path)
                ? Directory.EnumerateFiles(shelf.Path,"*.save").Where(path =>
                    Library.IgnoreCase.Equals(Path.GetExtension(path),".save")).Select(Path.GetFileName)
                : Enumerable.Empty<string>();
            if (!new HashSet<string>(current,Library.IgnoreCase).SetEquals(shelf.Files.Keys))
                throw new IOException("存档列表发生变化，请刷新后再创建快照。" + shelf.Path);
        }

        public Snapshot Create(string game, string label, Shelf left, Shelf right, SaveEntry favorite = null, bool generated = false, string[] galleryFields = null)
        {
            if (string.IsNullOrWhiteSpace(label) || label.Length > 80) throw new ArgumentException("请输入不超过 80 字的名称。");
            var record = new Snapshot { Game = game, Label = label.Trim(), Id = Guid.NewGuid().ToString("N"),
                Favorite = favorite != null, UtcTicks = DateTime.UtcNow.Ticks };
            var files = new List<(string Side, SaveEntry Entry)>();
            foreach (var shelf in new[] {left,right}.Where(x => x != null))
            {
                if (favorite == null && !string.IsNullOrEmpty(shelf.Problem))
                    throw new IOException("目录读取不完整，无法创建完整快照。请刷新后再试。" + shelf.Path);
                if (favorite == null) VerifyInventory(shelf);
                var entries = shelf.Files.Values.Where(f => favorite == null || f == favorite)
                    .OrderByDescending(f => f.Time).ToList();
                if (entries.Count == 0) continue;
                var part = new SnapshotPart { Side = shelf == left ? "A" : "B", Generated = generated,
                    GalleryFields = generated ? galleryFields : null,
                    LocalOnly=shelf.LocalOnly, CustomPath=shelf.CustomPath, GameRoot=generated ? shelf.Where.GameRoot : null,
                    OriginalPath = generated ? "独立副本 · 已验证读档" : shelf.Path,
                    Title = shelf.Title, Version = shelf.Version, SaveId = shelf.Where.SaveId,
                    Cover = Path.GetFileName(entries.FirstOrDefault(f => f.HasPreview)?.Path ?? entries[0].Path) };
                foreach (var e in entries)
                {
                    CheckEntry(e, e.Hash);
                    string name = Path.GetFileName(e.Path);
                    CheckName(name);
                    if (!Library.IgnoreCase.Equals(Path.GetDirectoryName(e.Path),shelf.Path))
                        throw new InvalidDataException("来源目录与存档不匹配。");
                    part.Files.Add(name, e.Hash);
                    files.Add((part.Side,e));
                }
                record.Parts.Add(part);
            }
            if (files.Count == 0) throw new IOException("当前没有可保存的进度。");
            string final = Folder(record.Id);
            string index = Json().Serialize(record);
            long needed = files.Sum(f => f.Entry.Size) + System.Text.Encoding.UTF8.GetByteCount(index);
            if (new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace < needed)
                throw new IOException("存放快照的磁盘空间不足，尚未开始复制。");
            string staging = final + ".pending";
            NoLinks(staging);
            Directory.CreateDirectory(staging);
            foreach (var part in record.Parts) Directory.CreateDirectory(Path.Combine(staging,part.Side));
            foreach (var item in files)
                Copy(item.Entry,Path.Combine(staging,item.Side,Path.GetFileName(item.Entry.Path)));
            if (favorite == null)
                foreach (var s in new[] {left,right}.Where(x => x != null)) VerifyInventory(s);
            // Only a closed, verified set becomes visible to the restore path.
            using (var stream = File.Open(Path.Combine(staging,"index.json"),FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(index);
                writer.Flush();
                stream.Flush(true);
            }
            Directory.Move(staging,final);
            record.Revision = Revision(index);
            return record;
        }

        Snapshot Read(string id,bool removed=false)
        {
            string path = Path.Combine(Folder(id,null,removed),"index.json");
            NoLinks(path);
            if (new FileInfo(path).Length > MaxIndex * 4) throw new InvalidDataException("快照索引过大。");
            string index=File.ReadAllText(path);
            var item = Json().Deserialize<Snapshot>(index);
            if (item == null || item.Id != id || string.IsNullOrWhiteSpace(item.Label) || item.Parts == null ||
                item.Parts.Count < 1 || item.Parts.Count > 2 || item.UtcTicks <= 0 || item.UtcTicks > DateTime.MaxValue.Ticks)
                throw new InvalidDataException("快照索引不完整。");
            var seen = new HashSet<string>();
            foreach (var part in item.Parts)
            {
                if (part == null || (part.Side != "A" && part.Side != "B") || !seen.Add(part.Side)
                    || part.Files == null || part.Files.Count == 0 || part.Cover == null || !part.Files.ContainsKey(part.Cover))
                    throw new InvalidDataException("快照文件列表无效。");
                foreach (var name in part.Files.Keys) CheckName(name);
            }
            item.Removed=removed;
            if(removed)item.RemovedAt=Directory.GetLastWriteTime(Path.GetDirectoryName(path));
            item.Revision=Revision(index);
            return item;
        }

        public List<Snapshot> List(bool removed=false)
        {
            var result = new List<Snapshot>();
            string location=removed ? RemovedRoot : root;
            NoLinks(location);
            if (!Directory.Exists(location)) return result;
            foreach (var dir in Directory.EnumerateDirectories(location))
            {
                string id = Path.GetFileName(dir);
                if (id.EndsWith(".pending",StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(new Snapshot { Id=id, Removed=removed, Problem="快照未完成，未用于恢复。" + dir });
                    continue;
                }
                if (!Guid.TryParseExact(id,"N",out _)) continue;
                try { result.Add(Read(id,removed)); }
                catch (Exception ex) { result.Add(new Snapshot { Id=id, Removed=removed, Problem="索引异常，已停用恢复。" + dir + "\n" + ex.Message }); }
            }
            return result.OrderByDescending(item => item.UtcTicks).ToList();
        }

        public Shelf Open(Snapshot item, SnapshotPart part)
        {
            if (item.Removed) throw new InvalidOperationException("请先从「已移除」中还原这条记录。");
            // Paths from the manifest are descriptive only. The restoration target
            // must be explicitly selected from the live scan, never from JSON.
            var folder = Folder(item.Id,part.Side);
            var shelf = new Shelf { LocalOnly=part.LocalOnly, CustomPath=part.CustomPath, Where = new Location { Path = folder, GameTitle = part.Title,
                Version = part.Version, SaveId = part.SaveId }, Key = part.SaveId ?? folder, IsSnapshot = true };
            foreach (var pair in part.Files)
            {
                CheckName(pair.Key);
                string path = Path.Combine(folder,pair.Key);
                NoLinks(path);
                var entry = SaveReader.Read(path);
                CheckEntry(entry,pair.Value);
                shelf.Files.Add(pair.Key,entry);
            }
            return shelf;
        }
    }
}
