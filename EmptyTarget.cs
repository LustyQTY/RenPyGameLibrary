using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SaveManager
{
    // Check the entire path from the drive down before inspecting any files in it.
    internal static class SlotDirectory
    {
        internal static bool Check(string folder, bool mayBeMissing)
        {
            if (!Regex.IsMatch(folder ?? "",@"\A[A-Za-z]:\\") || folder.Length <= 3 ||
                folder.IndexOf(':',2) >= 0 || folder.Split('\\').Any(p => p.EndsWith(".") || p.EndsWith(" ")) ||
                !Library.IgnoreCase.Equals(folder,Path.GetFullPath(folder)) ||
                new DriveInfo(folder.Substring(0,3)).DriveType == DriveType.Network)
                throw new IOException("请使用本机的存档目录，刷新后重试。");
            var chain = new Stack<string>();
            for (string path = folder; path != null; path = Path.GetDirectoryName(path))
                chain.Push(path);
            foreach (var path in chain)
            {
                FileAttributes attr;
                try { attr = File.GetAttributes(path); }
                catch (FileNotFoundException) when (mayBeMissing && path == folder) { return false; }
                catch (DirectoryNotFoundException) when (mayBeMissing && path == folder) { return false; }
                if ((attr & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
                    throw new IOException("存档目录已改变或是链接，请刷新后重试。\n" + path);
            }
            return true;
        }
    }

    // A blank cell represents a page/position, not a single engine-specific filename.
    // Keep the ordinary right-click editor's explicit overwrite workflow separate.
    internal static class EmptyTarget
    {
        static readonly Regex Numbered = new Regex(@"\A([0-9]+)-([0-9]+)(?:-LT[0-9]+)?\.save\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static bool Matches(string name, int page, int position)
        {
            var match = Numbered.Match(name);
            return match.Success && int.TryParse(match.Groups[1].Value,out int p) && p == page &&
                int.TryParse(match.Groups[2].Value,out int n) && n == position;
        }

        // Called while drawing or dragging. Never touch the filesystem here.
        internal static bool Occupied(IEnumerable<Shelf> locations, int page, int position)
        {
            if (page < 1 || position < 1 || locations == null) return true;
            bool found = false;
            foreach (var shelf in locations)
            {
                if (shelf == null) continue;
                found = true;
                if (shelf.IsSnapshot || !string.IsNullOrEmpty(shelf.Problem) ||
                    shelf.Files.Keys.Any(name => Matches(name,page,position))) return true;
            }
            return !found;
        }

        static bool Inspect(string folder, bool mayBeMissing, int page, int position)
        {
            if (!SlotDirectory.Check(folder,mayBeMissing)) return false;
            foreach (var file in Directory.EnumerateFileSystemEntries(folder,"*.save"))
                if (Matches(Path.GetFileName(file),page,position))
                    throw new IOException($"槽位 {page}-{position} 已有存档，已取消拖放。请刷新后重试。\n" + file);
            return true;
        }

        // Run immediately before EditSlots. SyncEngine separately verifies exact filenames
        // and hashes during the transaction. Here we also check unselected copies and aliases.
        internal static void Verify(IEnumerable<Shelf> locations, int page, int position, SlotChanges plan)
        {
            var shelves = locations?.Where(s => s != null).Distinct().ToArray();
            if (Occupied(shelves,page,position))
                throw new InvalidOperationException("无法确认目标格为空，请刷新存档并重新选择空位。");
            var invalid = new InvalidOperationException("拖放计划与选中的空位不符，请刷新后重试。");
            if (shelves.Any(s => !Regex.IsMatch(s.Where?.Path ?? "",@"\A[A-Za-z]:\\") ||
                !Library.IgnoreCase.Equals(s.Path,Path.GetFullPath(s.Path)))) throw invalid;
            if (plan?.Files == null || plan.Files.Count == 0 || plan.Files.Any(f => f == null) ||
                plan.Files[0].From == null || plan.Replaced != 0) throw invalid;
            var first = plan.Files[0];
            string source = Path.GetFileName(first.From);
            string target = SlotEditor.Name(source,page,position);
            if (!Library.IgnoreCase.Equals(target,plan.Destination) ||
                !shelves.Any(s => Library.IgnoreCase.Equals(Path.Combine(s.Path,source),first.From))) throw invalid;
            foreach (var item in plan.Files)
            {
                bool deleting = item.From == null;
                if (!shelves.Any(s => Library.IgnoreCase.Equals(Path.Combine(s.Path,deleting ? source : target),item.To)))
                    throw invalid;
                if (deleting)
                {
                    if (!Library.IgnoreCase.Equals(first.SourceHash,item.TargetHash) ||
                        !plan.Files.Any(f => f.From != null && Library.IgnoreCase.Equals(
                            Path.GetDirectoryName(item.To),Path.GetDirectoryName(f.To)))) throw invalid;
                }
                else if (!Library.IgnoreCase.Equals(first.From,item.From)) throw invalid;
            }
            try
            {
                foreach (var shelf in shelves)
                {
                    bool standard = shelf.Where.IsAppData || shelf.Where.GameRoot != null;
                    if (!Inspect(shelf.Path,standard && shelf.Files.Count == 0,page,position)) continue;
                    // A sync folder can appear after scanning, even when no mirror was listed.
                    if (standard || shelf.Where.IsPortable)
                    {
                        string mirror = Path.Combine(shelf.Path,"sync");
                        if (!shelves.Any(s => Library.IgnoreCase.Equals(s.Path,mirror)))
                            Inspect(mirror,true,page,position);
                    }
                }
            }
            catch (UnauthorizedAccessException ex) { throw new IOException("无法核对存档目录的访问权限，请刷新后重试。",ex); }
            catch (FileNotFoundException ex) { throw new IOException("存档目录已移走，请刷新后重试。",ex); }
            catch (DirectoryNotFoundException ex) { throw new IOException("存档目录不存在，请刷新后重试。",ex); }
        }
    }
}
