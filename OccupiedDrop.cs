using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SaveManager
{
    // A drag onto another card uses the two existing names. It never interprets
    // a missing target as permission to replace some other version of the slot.
    internal sealed class OccupiedDrop
    {
        public readonly Slot Source, Target;
        public readonly Shelf[] Locations;
        readonly Shelf left, right;
        static bool Same(string a,string b) => Library.IgnoreCase.Equals(a,b);

        internal OccupiedDrop(Slot source,Slot target,Shelf a,Shelf b)
        {
            Source = source;
            Target = target;
            left = a;
            right = b;
            Locations = new[] {a,b}.Concat(SlotEditor.Mirrors(a,b)).Where(x => x != null).ToArray();
        }

        internal static bool Usable(Slot slot) => slot != null && !slot.Restore && !slot.Incomplete &&
            slot.State != Status.Broken && SlotEditor.Numbered(slot);

        internal static string Issue(Slot source,Slot target)
        {
            if (!Usable(source) || !Usable(target)) return "存档异常或编号不受支持。";
            if (Same(source.Id,target.Id)) return "请选择另一个槽位。";
            if (!Same(source.Name.Substring(source.Id.Length),target.Name.Substring(target.Id.Length)))
                return "两个存档的 -LT 编号不同，无法直接互换或覆盖。";
            return null;
        }

        Shelf Owner(Slot slot,SaveEntry entry)
        {
            if (entry == null) return null;
            return slot.A == entry ? left : slot.B == entry ? right : null;
        }

        static SaveEntry Find(Shelf shelf,string name) => shelf.Files.TryGetValue(name,out var entry) ? entry : null;

        // Never include a different version simply because another directory was checked.
        internal string Restriction(Shelf shelf,SaveEntry from,SaveEntry to,bool swap)
        {
            var origin = Owner(Source,from);
            var destination = Owner(Target,to);
            if (origin == null || destination == null) return "请先选择两格要使用的进度。";
            if (shelf == null || !Locations.Contains(shelf) || shelf.IsSnapshot || shelf.Problem != null)
                return "目录不可用。";
            if (!Same(origin.Key,shelf.Key) || !Same(destination.Key,shelf.Key)) return "游戏标识不一致。";
            var old = Find(shelf,Target.Name);
            if (old != null && !Same(old.Hash,to.Hash)) return "目标格有其他进度。";
            var current = Find(shelf,Source.Name);
            if (swap && current != null && !Same(current.Hash,from.Hash)) return "来源格有其他进度。";
            return null;
        }

        internal SlotChanges Plan(bool swap,SaveEntry from,SaveEntry to,IEnumerable<Shelf> choices)
        {
            var issue = Issue(Source,Target);
            if (issue != null) throw new InvalidOperationException(issue);
            var origin = Owner(Source,from);
            var destination = Owner(Target,to);
            if (origin == null || destination == null) throw new InvalidOperationException("请先选择有冲突的存档版本。");
            SlotEditor.Verify(origin,from,Source.Name);
            SlotEditor.Verify(destination,to,Target.Name);
            if (Same(from.Hash,to.Hash)) throw new InvalidOperationException("这两份进度完全相同，无需操作。");
            var selected = choices.Distinct().ToList();
            if (selected.Count == 0) throw new InvalidOperationException("请勾选要处理的位置。");
            foreach (var shelf in selected)
            {
                string problem = Restriction(shelf,from,to,swap);
                if (problem != null) throw new InvalidOperationException(problem);
            }
            // Use an equivalent selected copy for the transaction when the UI preview
            // came from the other side. Swapping must include both original paths.
            SaveEntry SelectedCopy(string name,SaveEntry preview) => selected.Select(s => Find(s,name))
                .FirstOrDefault(e => e != null && Same(e.Hash,preview.Hash));
            to = SelectedCopy(Target.Name,to);
            if (to == null) throw new InvalidOperationException("请勾选包含目标存档的位置。");
            if (swap)
            {
                from = SelectedCopy(Source.Name,from);
                if (from == null) throw new InvalidOperationException("交换时还需勾选包含来源存档的位置。");
            }
            var plan = new SlotChanges { Destination = Target.Name };
            void Put(Shelf s,SaveEntry incoming,string name)
            {
                var old = Find(s,name);
                SlotEditor.Verify(s,old,name);
                plan.Files.Add(new CopyItem { From = incoming.Path, SourceHash = incoming.Hash,
                    To = old?.Path ?? Path.Combine(s.Path,name), TargetHash = old?.Hash });
            }
            foreach (var s in selected)
            {
                Put(s,from,Target.Name);
                if (swap) Put(s,to,Source.Name);
            }
            return plan;
        }

        internal Shelf[] Involved(SlotChanges plan)
        {
            var paths = new HashSet<string>(plan.Files.SelectMany(i => new[] {Path.GetDirectoryName(i.From),
                Path.GetDirectoryName(i.To)}),Library.IgnoreCase);
            return Locations.Where(s => paths.Contains(s.Path)).ToArray();
        }
    }
}
