using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SaveManager
{
    internal enum SlotAction { Copy, Move, Delete }

    internal sealed class SlotChanges
    {
        public List<CopyItem> Files = new List<CopyItem>();
        public string Destination;
        public int Added => Files.Count(x => x.From != null && x.TargetHash == null);
        public int Replaced => Files.Count(x => x.From != null && x.TargetHash != null);
        public int Deleted => Files.Count(x => x.From == null);
        public string Summary => $"新增 {Added} 份    ·    覆盖 {Replaced} 份    ·    删除 {Deleted} 份";
    }

    internal sealed class SlotLayout
    {
        public int Size, Columns;
        public bool Custom;

        internal static (SlotLayout Left,SlotLayout Right) ForPair(Shelf a,Shelf b)
        {
            var left = Inspect(a.Where.GameRoot);
            var right = Inspect(b?.Where.GameRoot);
            if (b != null && Library.IgnoreCase.Equals(a.Key,b.Key))
            {
                if (a.Where.GameRoot == null) left = right;
                if (b.Where.GameRoot == null) right = left;
            }
            return (left,right);
        }

        // Only accept literal desktop defaults, never evaluate a game's Python.
        public static SlotLayout Inspect(string gameRoot)
        {
            var layout = new SlotLayout();
            if (string.IsNullOrWhiteSpace(gameRoot)) return layout;
            int cols = 0, rows = 0;
            foreach (var name in new[] {"gui.rpy","options.rpy","screens.rpy"})
            {
                try
                {
                    var info = new FileInfo(Path.Combine(gameRoot,"game",name));
                    if (!info.Exists || info.Length > 1024*1024 || (info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (string line in File.ReadLines(info.FullName))
                    {
                        if (line.Length > 2048) continue;
                        var match = Regex.Match(line,@"^define\s+gui\.file_slot_(cols|rows)\s*=\s*([1-9][0-9]{0,2})\s*(?:#.*)?$");
                        if (match.Success)
                        {
                            int n = int.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture);
                            if (match.Groups[1].Value == "cols") cols = n; else rows = n;
                        }
                        if (Regex.IsMatch(line,@"^\s*(?:define\s+|\$\s*)?config\.(?:linear_saves_page_size|file_slotname_callback)\s*=\s*(?!\s*(?:None|False|0)\s*(?:#|$))\S"))
                            layout.Custom = true;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            layout.Size = cols * rows;
            layout.Columns = cols;
            return layout;
        }
    }

    internal static class SlotEditor
    {
        static readonly Regex Standard = new Regex(@"\A(?:(?:[1-9][0-9]*|auto|quick)-[1-9][0-9]*|quit_save)(-LT[0-9]+\.save)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        public static bool Numbered(Slot slot) => Standard.IsMatch(slot.Name);
        public static Shelf[] Mirrors(Shelf a,Shelf b) => new[] {a?.Mirror,b?.Mirror}
            .Where(x => x != null && x != a && x != b).Distinct().ToArray();

        public static int Number(string text)
        {
            if (text == null || !Regex.IsMatch(text,@"\A[1-9][0-9]*\z") ||
                !int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out int value))
                throw new InvalidOperationException("页码和格号请填写从 1 开始的整数。");
            return value;
        }

        public static string Name(string from, int page, int position)
        {
            var match = Standard.Match(from);
            if (!match.Success) throw new InvalidOperationException("这个存档采用自定义命名，无法安全换到数字槽位。");
            if (page <= 0 || position <= 0) throw new InvalidOperationException("页码和格号必须大于 0。");
            return page.ToString(CultureInfo.InvariantCulture) + "-" +
                position.ToString(CultureInfo.InvariantCulture) + match.Groups[1].Value;
        }

        public static (int Page, int Position) Suggest(Slot slot, int capacity, params Shelf[] shelves)
        {
            var used = new HashSet<string>(shelves.Where(x => x != null).SelectMany(x => x.Files.Keys),Library.IgnoreCase);
            // With an unknown layout, fill an existing gap or use the first slot
            // on a new page rather than assuming six or twelve slots per page.
            if (capacity < 1)
            {
                capacity = used.Select(n => Regex.Match(n,@"^[1-9][0-9]*-([1-9][0-9]*)-LT"))
                    .Where(m => m.Success).Select(m => int.TryParse(m.Groups[1].Value,out var n) ? n : 0)
                    .DefaultIfEmpty(1).Max();
                capacity = Math.Max(1,capacity);
            }
            for (int i = 0; i <= used.Count; i++)
            {
                int page = i / capacity + 1, position = i % capacity + 1;
                if (!used.Contains(Name(slot.Name,page,position))) return (page,position);
            }
            throw new InvalidOperationException("找不到可用的槽位。");
        }

        internal static void Verify(Shelf shelf,SaveEntry entry,string name)
        {
            if (shelf == null || shelf.IsSnapshot || !string.IsNullOrEmpty(shelf.Problem))
                throw new InvalidOperationException("目录不可用或未完整读取，请刷新。");
            shelf.Files.TryGetValue(name,out var current);
            if (entry != current || (entry != null && (!Library.IgnoreCase.Equals(entry.Path,Path.Combine(shelf.Path,name))
                || !string.IsNullOrEmpty(entry.Error) || string.IsNullOrWhiteSpace(entry.Hash))))
                throw new InvalidOperationException("存档异常或位置已改变，请刷新后重新检查。");
        }

        public static SlotChanges Plan(Slot slot,Shelf a,Shelf b,SlotAction action,bool fromA,
            bool useA,bool useB,int page = 0,int position = 0,SlotLayout layoutA = null,SlotLayout layoutB = null,
            IEnumerable<Shelf> mirrors = null)
        {
            if (!Enum.IsDefined(typeof(SlotAction),action) || slot.Restore || slot.Incomplete || a == null || useB && b == null ||
                (b != null && Library.IgnoreCase.Equals(a.Path,b.Path)))
                throw new InvalidOperationException("请先检查存档位置。");
            var result = new SlotChanges();
            var source = fromA ? slot.A : slot.B;
            bool remove = action == SlotAction.Delete;
            if (!remove)
            {
                if (source == null) throw new InvalidOperationException("请先选择要使用的进度。");
                Verify(fromA ? a : b,source,slot.Name);
                if (action == SlotAction.Move && !(fromA ? useA : useB))
                    throw new InvalidOperationException("移动时需要选中来源所在的目录。");
                result.Destination = Name(slot.Name,page,position);
                if (Library.IgnoreCase.Equals(result.Destination,slot.Name))
                    throw new InvalidOperationException("目标与原槽位相同，请选择其他位置。");
            }
            var deletes = new List<CopyItem>();
            var chosen = new List<Shelf>();
            if (useA) chosen.Add(a);
            if (useB) chosen.Add(b);
            foreach (var extra in mirrors ?? Enumerable.Empty<Shelf>())
            {
                if (!Mirrors(a,b).Contains(extra) || !extra.IsSync || chosen.Contains(extra))
                    throw new InvalidOperationException("额外目录与当前槽位不符。");
                chosen.Add(extra);
            }
            if (chosen.Count == 0) throw new InvalidOperationException("至少选择一个要处理的位置。");
            foreach (var shelf in chosen)
            {
                SaveEntry old;
                if (shelf == a) old = slot.A;
                else if (shelf == b) old = slot.B;
                else shelf.Files.TryGetValue(slot.Name,out old);
                var layout = shelf == a || shelf == a.Mirror ? layoutA : layoutB;
                Verify(shelf,old,slot.Name);
                if (!remove)
                {
                    if (layout?.Custom == true)
                        throw new InvalidOperationException("检测到自定义槽位编号，请在游戏内另存。");
                    if (layout != null && layout.Size > 0 && position > layout.Size)
                        throw new InvalidOperationException($"此版本每页有 {layout.Size} 格，请改选页码或格号。");
                    shelf.Files.TryGetValue(result.Destination,out var dest);
                    Verify(shelf,dest,result.Destination);
                    if (dest == null || !Library.IgnoreCase.Equals(dest.Hash,source.Hash))
                        result.Files.Add(new CopyItem { From = source.Path, SourceHash = source.Hash,
                            To = dest?.Path ?? Path.Combine(shelf.Path,result.Destination), TargetHash = dest?.Hash });
                    else if (action == SlotAction.Move)
                        // Moving must pin the matching destination too. If the file
                        // changed after preview, deleting the source would lose data.
                        throw new InvalidOperationException("目标已有相同进度。请选另一格，或核对后单独删除原槽。");
                }
                if (action == SlotAction.Copy || old == null) continue;
                if (!remove && !Library.IgnoreCase.Equals(old.Hash,source.Hash))
                    throw new InvalidOperationException("原槽两边进度不同。请只移动来源目录，或使用复制保留两份。");
                deletes.Add(new CopyItem { To = old.Path, TargetHash = old.Hash });
            }
            result.Files.AddRange(deletes);
            if (result.Files.Count == 0)
                throw new InvalidOperationException(remove ? "选中的位置没有这份存档。" : "目标已有相同进度，无需复制。");
            return result;
        }
    }
}
