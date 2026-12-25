using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace SaveManager
{
    public sealed class CopyItem
    {
        public string From, To, SourceHash, TargetHash;
    }

    public sealed class BackupInfo
    {
        public string Id, Title, Problem;
        public string[] Targets;
        public DateTime Time;
        public int Count;
    }

    // An immutable journal and both file versions are durable before the first
    // live change. Comparing the destination to both hashes makes undo resumable.
    public sealed class SyncEngine
    {
        private sealed class Journal
        {
            public int Format;
            public long UtcTicks;
            public string Title;
            public List<CopyItem> Items;
        }

        private const string Active = "active.json", Pending = "pending.json", Undone = "undone.json";
        private const string Manifest = "manifest.bak";
        private const int SlotEdit = 2, SlotSwap = 3, SlotOverwrite = 4, GalleryMerge = 5;
        private static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
        private readonly string root;
        private readonly Func<string, long> availableSpace;

        public SyncEngine(string backupRoot) : this(backupRoot, drive => new DriveInfo(drive).AvailableFreeSpace) { }

        internal SyncEngine(string backupRoot, Func<string, long> availableSpace)
        {
            root = Path.GetFullPath(backupRoot).TrimEnd('\\');
            if (root.Length < 3) throw new ArgumentException("备份必须使用独立的文件夹。");
            this.availableSpace = availableSpace;
        }

        private static void CheckPath(string path, bool inspect = true)
        {
            if (path == null || !Regex.IsMatch(path, @"^[A-Za-z]:\\") ||
                !Same.Equals(path, Path.GetFullPath(path)) || path.IndexOf(':', 2) != -1 ||
                path.Split('\\').Any(part => part.EndsWith(".") || part.EndsWith(" ")))
                throw new IOException("请使用本机绝对路径，不能包含相对目录或特殊路径。");

            if (!inspect) return;
            for (string p = path; p != null; p = Path.GetDirectoryName(p))
            {
                try
                {
                    if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("为保护存档，不通过链接或联接点写入：" + p);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetLongPathName(string path, StringBuilder result, int size);

        // A missing game/saves leaf may sit below an existing 8.3 alias.
        private static string Expand(string dir)
        {
            if (dir == null) throw new IOException("无法核对存档目录，请检查磁盘是否可用。");
            if (!Directory.Exists(dir))
                return Path.Combine(Expand(Path.GetDirectoryName(dir)), Path.GetFileName(dir));
            var name = new StringBuilder(32768);
            uint n = GetLongPathName(dir, name, name.Capacity);
            if (n == 0 || n >= name.Capacity) throw new IOException("无法核对存档目录的完整路径：" + dir);
            return name.ToString();
        }

        private static bool ValidHash(string value) =>
            Regex.IsMatch(value ?? "", @"\A[0-9a-fA-F]{64}\z");

        private static bool ManualSlot(string source, string target)
        {
            const RegexOptions flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            var suffix = Regex.Match(source, @"-LT[0-9]+\.save\z", flags);
            return suffix.Success && target.EndsWith(suffix.Value, StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(target, @"\A[1-9][0-9]*-[1-9][0-9]*-LT[0-9]+\.save\z", flags);
        }

        private static readonly Regex StandardSlot = new Regex(
            @"\A(?:(?:[1-9][0-9]*|auto|quick)-[1-9][0-9]*|quit_save)(-LT[0-9]+\.save)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Only a swap may write back to its own sources. It must be a two-way
        // exchange repeated in full in each selected directory, never a chain.
        private static void ValidateSwap(List<CopyItem> items, Dictionary<string,string> sources, HashSet<string> targets)
        {
            var pair = sources.Keys.ToArray();
            if (pair.Length != 2 || !pair.All(targets.Contains) ||
                Same.Equals(Path.GetFileName(pair[0]), Path.GetFileName(pair[1])) ||
                Same.Equals(sources[pair[0]], sources[pair[1]]) ||
                items.GroupBy(i => Path.GetDirectoryName(i.To), Same).Any(g => g.Count() != 2))
                throw new IOException("交换需要两份不同的存档，每个目录都必须包含两个方向。");
            foreach (var item in items)
            {
                string other = Same.Equals(item.From, pair[0]) ? pair[1] : pair[0];
                if (!Same.Equals(Path.GetFileName(item.To), Path.GetFileName(other)) ||
                    (item.TargetHash == null ? Same.Equals(item.To, other) : !Same.Equals(item.TargetHash, sources[other])))
                    throw new IOException("交换的原槽版本不一致，请先核对两边的进度。");
            }
        }

        private void Validate(Journal journal, bool live = true, bool readSources = false)
        {
            var items = journal.Items;
            bool edit = journal.Format == SlotEdit;
            bool swap = journal.Format == SlotSwap, overwrite = journal.Format == SlotOverwrite;
            if (items == null || items.Count == 0) throw new IOException("没有待处理的存档。");
            var targets = new HashSet<string>(Same);
            var sources = new Dictionary<string, string>(Same);
            var expanded = new Dictionary<string, string>(Same);
            string backups = live ? Expand(root) : root;
            string snapshots = Path.Combine(Path.GetDirectoryName(backups), "Snapshots");

            string SavePath(string path, bool inspect)
            {
                CheckPath(path, inspect);
                var name = Path.GetFileName(path);
                if (journal.Format == GalleryMerge ? !Same.Equals(name,"persistent") :
                    name.Length <= 5 || !Same.Equals(Path.GetExtension(name), ".save") ||
                    name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[\d¹²³]|LPT[\d¹²³]) *\.", RegexOptions.IgnoreCase))
                    throw new IOException("只能处理有效的 .save 存档文件。");
                if (!inspect) return path;
                string folder = Path.GetDirectoryName(path);
                if (!expanded.TryGetValue(folder, out string full))
                    expanded[folder] = full = Expand(folder);
                return Path.Combine(full, name);
            }

            foreach (var item in items)
            {
                if (item == null) throw new IOException("备份清单缺少文件信息。");
                string target = SavePath(item.To, live);
                if (!targets.Add(target) ||
                    target.StartsWith(backups + "\\", StringComparison.OrdinalIgnoreCase) ||
                    target.StartsWith(snapshots + "\\", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("同步目标重复或位于备份、快照目录中：" + item.To);
                if (readSources) item.To = target; // Persist full names instead of reusable 8.3 aliases.
                if (item.From == null)
                {
                    // Only an explicit edit may remove a file. A move is a fan-out
                    // of copies followed by one deletion of that same source version.
                    if (!edit || item.SourceHash != null || !ValidHash(item.TargetHash) ||
                        (sources.TryGetValue(target, out string seen) && !Same.Equals(seen, item.TargetHash)))
                        throw new IOException("删除必须指定已核对的原存档及其校验值。");
                    continue;
                }
                // Undo uses only the archived bytes, even after the old game has moved.
                string source = SavePath(item.From, readSources);
                if (readSources) item.From = source;
                if (!ValidHash(item.SourceHash) || (item.TargetHash != null && !ValidHash(item.TargetHash)) ||
                    (sources.TryGetValue(source, out string hash) && !Same.Equals(hash, item.SourceHash)))
                    throw new IOException("存档校验值无效或前后不一致。");
                if (!swap && (targets.Contains(source) || sources.ContainsKey(target)))
                    throw new IOException("不能覆盖来源存档，也不能从已删除或已更改的槽位复制。");
                string from = Path.GetFileName(source), to = Path.GetFileName(target);
                if (swap || overwrite)
                {
                    var match = StandardSlot.Match(from);
                    if (!match.Success || !StandardSlot.IsMatch(to) || Same.Equals(from, to) ||
                        !to.EndsWith(match.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("覆盖或交换必须选择两个不同的标准槽位，并保留相同的 -LT 编号。");
                }
                else if (edit ? !ManualSlot(from, to) : !Same.Equals(from, to))
                    throw new IOException(edit ? "另存目标必须是正整数页号和槽号，并保留原有 -LT 编号。"
                                               : "同步时来源和目标的存档文件名必须相同。");
                sources[source] = item.SourceHash;
            }
            if (swap) ValidateSwap(items, sources, targets);
            if (journal.Format == GalleryMerge && (sources.Count!=1 || items.Count>4))
                throw new IOException("画廊合并需要一份已验证的来源。");
            if (overwrite && (sources.Count != 1 || items.All(i => i.TargetHash == null) ||
                items.Select(i => Path.GetFileName(i.To)).Distinct(Same).Count() != 1))
                throw new IOException("覆盖需要一份来源和一个已有存档的目标槽位。");
        }

        internal static string Digest(string path)
        {
            CheckPath(path);
            try
            {
                using (var f = File.OpenRead(path))
                using (var sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private static void Verify(string path, string expected)
        {
            if (!Same.Equals(Digest(path), expected))
                throw new IOException("存档已发生变化，请刷新后重新核对：" + path);
        }

        private static void CopyChecked(string source, string target, string expected)
        {
            CheckPath(source);
            CheckPath(target);
            using (var input = File.OpenRead(source))
            {
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                    output.Flush(true);
                }
                File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
            }
            Verify(target, expected);
        }

        private static string TargetFolder(string dest)
        {
            string dir = Path.GetDirectoryName(dest);
            CheckPath(dest);
            if (!Directory.Exists(dir) && !Directory.Exists(Path.GetDirectoryName(dir)))
                throw new IOException("目标存档目录的上级不存在，请检查游戏路径：" + dir);
            return dir;
        }

        // Estimate peak space separately per volume. Old bytes are freed only
        // after the staged replacement reaches disk. Actual writes can still fail.
        private void CheckSpace(long archives, IEnumerable<(string To, long Incoming, long Old)> writes)
        {
            var remaining = new Dictionary<string, long>(Same);
            void Reserve(string path, long bytes, long released)
            {
                string drive = Path.GetPathRoot(path);
                if (!remaining.TryGetValue(drive, out long free)) free = availableSpace(drive);
                if (bytes > free)
                    throw new IOException($"磁盘 {drive} 可用空间不足，还需至少 {(bytes - free + 1023) / 1024:N0} KB。尚未写入存档。");
                remaining[drive] = free - bytes + released;
            }
            if (archives > 0) Reserve(root, archives, 0);
            foreach (var w in writes) Reserve(w.To, w.Incoming, w.Old);
        }

        // Stage beside the destination to keep the final move on the same volume.
        // Capture the displaced file too, in case a rename raced with Verify.
        private static void Install(string dest, string before, string backup, string after)
        {
            string dir = TargetFolder(dest);
            Directory.CreateDirectory(dir);
            string temp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".tmp");
            string displaced = temp + ".old";
            try
            {
                if (after != null) CopyChecked(backup, temp, after);
                // Deny in-place writers from the final check through the atomic swap.
                using var guard = before == null ? null :
                    File.Open(dest, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                Verify(dest, before);
                if (before == null) File.Move(temp, dest);
                else
                {
                    try
                    {
                        if (after == null) File.Move(dest, displaced);
                        else File.Replace(temp, dest, displaced);
                        Verify(displaced, before);
                        File.Delete(displaced);
                    }
                    catch (Exception ex)
                    {
                        if (!File.Exists(displaced)) throw;
                        // ReplaceFile can fail after it has already moved the original.
                        // Restore the original only if its name is still unoccupied.
                        if (!File.Exists(dest))
                        {
                            try { File.Move(displaced, dest); }
                            catch (IOException) { }
                            catch (UnauthorizedAccessException) { }
                            if (!File.Exists(displaced)) throw;
                        }
                        throw new IOException("写入时原文件发生变化或被占用，已保留现场文件，请核对：" + displaced, ex);
                    }
                }
                Verify(dest, after);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static string Archive(string dir, int i, bool original)
        {
            return Path.Combine(dir, (i + 1).ToString("D4") + (original ? ".before.bak" : ".after.bak"));
        }

        private FileStream Acquire()
        {
            string path = Path.Combine(root, "sync.lock");
            CheckPath(path);
            Directory.CreateDirectory(root);
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        private static BackupInfo Info(string dir, Journal journal, bool pending)
        {
            return new BackupInfo {
                Id = Path.GetFileName(dir), Title = (pending ? "【未完成】" : "") + journal.Title,
                Time = new DateTime(journal.UtcTicks, DateTimeKind.Utc).ToLocalTime(), Count = journal.Items.Count,
                Targets = journal.Items.Select(i => Path.GetDirectoryName(i.To)).Distinct(Same).ToArray()
            };
        }

        private static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        public BackupInfo Apply(IEnumerable<CopyItem> items, string title) => Commit(items, title, 1);

        // From/SourceHash both null means delete. TargetHash always describes
        // the pre-edit file (null only when copying to a previously empty slot).
        public BackupInfo EditSlots(IEnumerable<CopyItem> items, string title) => Commit(items, title, SlotEdit);
        public BackupInfo SwapSlots(IEnumerable<CopyItem> items, string title) => Commit(items, title, SlotSwap);
        public BackupInfo OverwriteSlots(IEnumerable<CopyItem> items, string title) => Commit(items, title, SlotOverwrite);
        internal BackupInfo ApplyGallery(IEnumerable<CopyItem> items, string title) => Commit(items,title,GalleryMerge);

        private BackupInfo Commit(IEnumerable<CopyItem> items, string title, int format)
        {
            using (Acquire())
            {
                var journal = new Journal { Format = format, UtcTicks = DateTime.UtcNow.Ticks, Title = title,
                    Items = items?.Select(i => i == null ? null : new CopyItem {
                        From = i.From, To = i.To, SourceHash = i.SourceHash, TargetHash = i.TargetHash
                    }).ToList() };
                Validate(journal, readSources: true);
                var writes = new List<(string To, long Incoming, long Old)>();
                foreach (var item in journal.Items)
                {
                    if (item.From != null) Verify(item.From, item.SourceHash);
                    Verify(item.To, item.TargetHash);
                    TargetFolder(item.To);
                    writes.Add((item.To, item.From == null ? 0 : new FileInfo(item.From).Length,
                        item.TargetHash == null ? 0 : new FileInfo(item.To).Length));
                }
                var data = Encoding.UTF8.GetBytes(Json().Serialize(journal));
                CheckSpace(2 * data.LongLength + writes.Sum(w => w.Incoming + w.Old), writes);
                string dir = Path.Combine(root, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                for (int i = 0; i < journal.Items.Count; i++)
                {
                    var item = journal.Items[i];
                    if (item.From != null) CopyChecked(item.From, Archive(dir, i, false), item.SourceHash);
                    if (item.TargetHash != null) CopyChecked(item.To, Archive(dir, i, true), item.TargetHash);
                }
                string pending = Path.Combine(dir, Pending);
                foreach (string path in new[] { Path.Combine(dir, Manifest), pending + ".tmp" })
                {
                    using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                    file.Write(data, 0, data.Length);
                    file.Flush(true);
                }
                File.Move(pending + ".tmp", pending);
                bool occupied = format == SlotSwap || format == SlotOverwrite || format == GalleryMerge;
                int installed = 0;
                try
                {
                    // All originals and both incoming versions are now durable. A swap
                    // must read the archived bytes, since its first write replaces a source.
                    if (occupied)
                        foreach (var item in journal.Items) Verify(item.To, item.TargetHash);
                    // Two locations can contain identical originals. Pin every
                    // destination of that version before removing either original.
                    var copies = journal.Items.Select((item, index) => (item, index))
                        .Where(c => c.item.From != null).ToLookup(c => c.item.SourceHash, Same);
                    for (int i = 0; i < journal.Items.Count; i++)
                    {
                        var item = journal.Items[i];
                        if (item.From != null)
                        {
                            if (format != SlotSwap) Verify(item.From, item.SourceHash);
                            if (Same.Equals(item.SourceHash, item.TargetHash))
                            {
                                Verify(item.To, item.TargetHash);
                                continue; // Preserve the original timestamp too.
                            }
                        }
                        else
                        {
                            foreach (var copy in copies[item.TargetHash].TakeWhile(c => c.index < i))
                                Verify(copy.item.To, copy.item.SourceHash);
                        }
                        using var original = item.TargetHash == null ? null : File.OpenRead(Archive(dir, i, true));
                        if (original != null) Verify(Archive(dir, i, true), item.TargetHash);
                        Install(item.To, item.TargetHash, Archive(dir, i, false), item.SourceHash);
                        installed = i + 1;
                    }
                    if (occupied)
                        foreach (var item in journal.Items) Verify(item.To, item.SourceHash);
                    File.Move(pending, Path.Combine(dir, Active));
                    return Info(dir, journal, false);
                }
                catch (Exception ex)
                {
                    if (occupied)
                    {
                        try { UndoLocked(dir, installed); }
                        catch (Exception rollback)
                        {
                            throw new IOException("操作中断，无法安全回退。请在备份记录中核对并撤销未完成的批次。\n" +
                                ex.Message + "\n" + rollback.Message, ex);
                        }
                        throw new IOException("操作未完成，已恢复原来的存档。\n" + ex.Message, ex);
                    }
                    throw new IOException("操作中断，部分存档可能已更改。请在备份记录中撤销未完成的批次。\n" + ex.Message, ex);
                }
            }
        }

        private static byte[] ReadBytes(string path)
        {
            CheckPath(path);
            if (new FileInfo(path).Length > 64 * 1024 * 1024) throw new IOException("备份记录过大。");
            return File.ReadAllBytes(path);
        }

        // Version 1.0 stored just the status-named JSON. New batches also keep
        // an independent copy so valid-but-damaged JSON cannot redirect an undo.
        private Journal Read(string dir, out bool pending)
        {
            CheckPath(dir);
            pending = File.Exists(Path.Combine(dir, Pending));
            bool active = File.Exists(Path.Combine(dir, Active));
            if (File.Exists(Path.Combine(dir, Undone)) || (pending && active))
                throw new IOException("该批次已撤销或记录状态不一致。");
            if (!pending && !active) throw new IOException("未找到完整的备份记录。");
            var bytes = ReadBytes(Path.Combine(dir, pending ? Pending : Active));
            string copy = Path.Combine(dir, Manifest);
            bool hasCopy = File.Exists(copy);
            if (hasCopy && !bytes.SequenceEqual(ReadBytes(copy)))
                throw new IOException("备份记录与原始清单不一致，请核对 manifest.bak。");
            Journal journal;
            try { journal = Json().Deserialize<Journal>(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\ufeff')); }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException ||
                                      e is FormatException || e is OverflowException)
            { throw new IOException("无法解析备份记录。", e); }
            if (journal == null || journal.UtcTicks <= 0 || journal.UtcTicks > DateTime.MaxValue.Ticks ||
                (journal.Format != 0 && journal.Format != 1 && journal.Format != SlotEdit &&
                 journal.Format != SlotSwap && journal.Format != SlotOverwrite && journal.Format != GalleryMerge))
                throw new IOException("备份记录的格式或时间异常。");
            if (journal.Format != 0 && !hasCopy) throw new IOException("缺少原始清单 manifest.bak。");
            Validate(journal, live: false);
            return journal;
        }

        public List<BackupInfo> History()
        {
            var result = new List<BackupInfo>();
            CheckPath(root);
            if (!Directory.Exists(root)) return result;
            foreach (string dir in Directory.EnumerateDirectories(root))
            {
                if (!Guid.TryParseExact(Path.GetFileName(dir), "N", out _)) continue;
                try
                {
                    CheckPath(dir);
                    if (File.Exists(Path.Combine(dir, Undone)) && !File.Exists(Path.Combine(dir, Active)) &&
                        !File.Exists(Path.Combine(dir, Pending))) continue;
                    var journal = Read(dir, out bool pending);
                    result.Add(Info(dir, journal, pending));
                }
                catch (Exception e) when (!(e is OutOfMemoryException))
                {
                    result.Add(new BackupInfo { Id = Path.GetFileName(dir), Title = "【记录异常】请核对备份文件夹",
                        Problem = e.Message + "\n" + dir, Targets = new[] { dir }, Time = DateTime.MinValue });
                }
            }
            return result.OrderByDescending(i => i.Time).ToList();
        }

        public void Undo(string id)
        {
            if (!Guid.TryParseExact(id, "N", out Guid guid)) throw new IOException("无效的备份编号。");
            using (Acquire()) UndoLocked(Path.Combine(root, guid.ToString("N")));
        }

        private void UndoLocked(string dir, int installed = int.MaxValue)
        {
            string active = Path.Combine(dir, Active), pending = Path.Combine(dir, Pending);
            var journal = Read(dir, out bool interrupted);
            Validate(journal);
            var restore = new List<int>();
            var writes = new List<(string To, long Incoming, long Old)>();
            // Undo a move in reverse: restore the old slot before removing
            // any of its copies, so an interruption leaves a live copy.
            var order = Enumerable.Range(0, journal.Items.Count);
            if (journal.Format >= SlotEdit) order = order.Reverse();
            foreach (int i in order)
            {
                var item = journal.Items[i];
                string hash = Digest(item.To);
                if (Same.Equals(hash, item.TargetHash)) continue;
                // Automatic rollback must not claim an uncommitted file that
                // appeared independently, even if it has the expected bytes.
                if (i >= installed || !Same.Equals(hash, item.SourceHash))
                    throw new IOException("此存档已变化，为保护新进度，本次未执行撤销。\n" + item.To +
                        (item.TargetHash == null ? "\n此槽位原本为空。写入时的副本：" + Archive(dir, i, false) :
                            "\n操作前的副本：" + Archive(dir, i, true)) +
                        "\n如需单独取回，请将副本复制到其他文件夹，并改名为 " + Path.GetFileName(item.To) + "。");
                TargetFolder(item.To);
                if (item.SourceHash != null) Verify(Archive(dir, i, false), item.SourceHash);
                if (item.TargetHash != null) Verify(Archive(dir, i, true), item.TargetHash);
                writes.Add((item.To, item.TargetHash == null ? 0 : new FileInfo(Archive(dir, i, true)).Length,
                    item.SourceHash == null ? 0 : new FileInfo(item.To).Length));
                restore.Add(i);
            }
            CheckSpace(0, writes);
            if (!interrupted) File.Move(active, pending);
            try
            {
                foreach (int i in restore)
                {
                    var item = journal.Items[i];
                    Install(item.To, item.SourceHash, Archive(dir, i, true), item.TargetHash);
                }
                File.Move(pending, Path.Combine(dir, Undone));
            }
            catch (Exception ex)
            {
                throw new IOException("撤销中断，可能已恢复部分存档。请排除问题后再次撤销未完成的批次。\n" +
                    ex.Message + "\n备份目录：" + dir, ex);
            }
        }
    }
}
