using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SaveManager
{
    // Compare the two logical slot addresses with the scan. The transaction checks
    // hashes for actual source/target files, but cannot see alternate filenames.
    internal static class PairGuard
    {
        static readonly Regex Address = new Regex(
            @"\A(?:(0*[1-9][0-9]*|auto|quick)-0*([1-9][0-9]*)|(quit_save))(?:-LT[0-9]+)?\.save\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static string Id(string name)
        {
            var m = Address.Match(name);
            if (!m.Success) return null;
            return m.Groups[3].Success ? "quit_save" : m.Groups[1].Value.TrimStart('0') + "-" + m.Groups[2].Value;
        }

        internal static void Verify(IEnumerable<Shelf> involved, string sourceName, string targetName)
        {
            var names = new[] { sourceName,targetName };
            var shelves = involved?.Where(s => s != null).Distinct().ToArray();
            if (shelves == null || shelves.Length == 0 ||
                shelves.Any(s => s.Where == null || s.IsSnapshot || !string.IsNullOrEmpty(s.Problem)) ||
                names.Any(n => string.IsNullOrEmpty(n) || !SlotEditor.Numbered(new Slot { Name = n })))
                throw new InvalidOperationException("存档位置或编号不完整，请刷新后重试。");
            var ids = new HashSet<string>(names.Select(Id),Library.IgnoreCase);
            if (ids.Count != 2) throw new InvalidOperationException("请选择两个不同的存档格。");

            void Inspect(string folder, Shelf scanned)
            {
                var expected = new HashSet<string>(names.Where(n => scanned?.Files.ContainsKey(n) == true),Library.IgnoreCase);
                foreach (var file in Directory.EnumerateFileSystemEntries(folder,"*.save"))
                {
                    string name = Path.GetFileName(file);
                    if (!ids.Contains(Id(name))) continue;
                    if (!expected.Remove(name) ||
                        (File.GetAttributes(file) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                        throw new IOException("发现该格的新存档、其他版本或链接，请刷新后核对。\n" + file);
                }
                if (expected.Count != 0)
                    throw new IOException("存档已移走，请刷新后核对。\n" + Path.Combine(folder,expected.First()));
            }

            try
            {
                var folders = new List<(string Path,Shelf Shelf)>();
                foreach (var shelf in shelves)
                {
                    bool standard = shelf.Where.IsAppData || shelf.Where.GameRoot != null;
                    if (!SlotDirectory.Check(shelf.Path,standard && shelf.Files.Count == 0)) continue;
                    folders.Add((shelf.Path,shelf));
                    // A known mirror left unchecked by the user stays outside this operation.
                    if (shelf.Mirror != null || !(standard || shelf.Where.IsPortable)) continue;
                    var sync = Path.Combine(shelf.Path,"sync");
                    if (!shelves.Any(s => Library.IgnoreCase.Equals(sync,s.Path)) && SlotDirectory.Check(sync,true))
                        folders.Add((sync,null));
                }
                foreach (var folder in folders) Inspect(folder.Path,folder.Shelf);
            }
            catch (UnauthorizedAccessException ex) { throw new IOException("无法读取存档目录，请核对访问权限。",ex); }
            catch (FileNotFoundException ex) { throw new IOException("存档或目录已移走，请刷新后重试。",ex); }
            catch (DirectoryNotFoundException ex) { throw new IOException("存档目录已失效，请刷新后重试。",ex); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException)
            { throw new IOException("存档目录无效，请刷新后重试。",ex); }
        }
    }
}
