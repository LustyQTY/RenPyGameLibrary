using System;
using System.Collections.Generic;
using System.Linq;

namespace SaveManager
{
    // Index the occupied cells only. A lone save on page 999999 must not allocate
    // the intervening pages or turn the empty cells into real, synchronizable slots.
    internal sealed class ManualPages
    {
        readonly Dictionary<(int Page,int Position),Slot> cells = new Dictionary<(int,int),Slot>();
        readonly HashSet<(int Page,int Position)> reserved = new HashSet<(int,int)>();
        readonly Dictionary<int,int> counts = new Dictionary<int,int>();
        internal int Size, Columns;
        internal bool Estimated;
        internal string Problem;
        internal int Count(int page) => counts.TryGetValue(page,out int n) ? n : 0;
        internal Slot At(int page,int position) => cells.TryGetValue((page,position),out var slot) ? slot : null;
        internal bool Free(int page,int position) => Problem == null && page > 0 && position > 0 && position <= Size &&
            At(page,position) == null && !reserved.Contains((page,position));
        internal IEnumerable<int> Used => counts.Keys.OrderBy(n => n);

        static bool Parse(Slot slot,out int page,out int position)
        {
            page = position = 0;
            var parts = slot.Id.Split('-');
            return parts.Length == 2 && int.TryParse(parts[0],out page) && page > 0 &&
                int.TryParse(parts[1],out position) && position > 0;
        }

        internal static ManualPages Build(IEnumerable<Slot> slots,Shelf a,Shelf b)
        {
            var result = new ManualPages();
            var (left,right) = SlotLayout.ForPair(a,b);
            ManualPages Unsupported(string issue)
            {
                result.Problem = issue;
                return result;
            }
            var mirrors = SlotEditor.Mirrors(a,b);
            if (new[] {a,b}.Concat(mirrors).Any(s => s?.Problem != null))
                return Unsupported("有目录未完整读取");
            if (left.Custom || right.Custom) return Unsupported("游戏使用自定义编号");
            if (left.Size > 0 && right.Size > 0 && left.Size != right.Size)
                return Unsupported("两个版本的每页格数不同");
            var layout = left.Size > 0 ? left : right;
            int highest = 0;
            foreach (var slot in slots.Where(s => s.Kind == SlotKind.Manual))
            {
                if (!Parse(slot,out int page,out int pos)) return Unsupported("存在非常规页码或格号");
                if (result.At(page,pos) != null) return Unsupported("同一格有多个版本的存档");
                result.cells.Add((page,pos),slot);
                result.counts[page] = result.Count(page) + 1;
                highest = Math.Max(highest,pos);
            }
            foreach (var name in mirrors.SelectMany(s => s.Files.Keys))
            {
                var slot = new Slot { Name = name };
                if (slot.Kind != SlotKind.Manual || !Parse(slot,out int page,out int pos)) continue;
                if (result.At(page,pos) == null && result.reserved.Add((page,pos)))
                    result.counts[page] = result.Count(page) + 1;
                highest = Math.Max(highest,pos);
            }
            result.Estimated = layout.Size < 1;
            result.Size = result.Estimated ? Math.Max(6,highest) : layout.Size;
            if (highest > result.Size || result.Size > 60) return Unsupported("现有格号与常规页面布局不匹配");
            result.Columns = result.Estimated ? (result.Size % 4 == 0 ? 4 : 3) : layout.Columns;
            return result;
        }
    }
}
