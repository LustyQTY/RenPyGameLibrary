using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace SaveManager
{
    // Restrict checks to launchers in the affected installations. An unrelated
    // process with the same executable name must never block another game.
    internal static class GameActivity
    {
        public static IEnumerable<string> AffectedRoots(IEnumerable<Shelf> shelves,IEnumerable<string> targets)
        {
            var all = shelves.ToList();
            var paths = new HashSet<string>(targets,Library.IgnoreCase);
            var keys = new HashSet<string>(all.Where(s => paths.Contains(s.Path)).Select(s => s.Key),Library.IgnoreCase);
            return all.Where(s => s.Where.GameRoot != null && (keys.Contains(s.Key) || paths.Contains(s.Path)))
                .Select(s => s.Where.GameRoot).Distinct(Library.IgnoreCase);
        }

        internal static bool Matches(string root, string launcher, string executable)
        {
            string lib = Path.Combine(root,"lib") + "\\";
            return Library.IgnoreCase.Equals(launcher,executable) ||
                (executable.StartsWith(lib,StringComparison.OrdinalIgnoreCase) &&
                    Library.IgnoreCase.Equals(Path.GetFileName(launcher),Path.GetFileName(executable)));
        }

        public static void Check(IEnumerable<string> roots)
        {
            foreach (string root in roots)
            {
                if (!Directory.Exists(Path.Combine(root,"lib")) && !File.Exists(Path.Combine(root,"renpy","__init__.py"))) continue;
                string[] launchers;
                try { launchers = Directory.GetFiles(root,"*.exe"); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { continue; }
                var recognized = Discovery.FindLaunchers(root);
                foreach (var launcher in launchers)
                {
                    var name = Path.GetFileNameWithoutExtension(launcher);
                    if (string.IsNullOrEmpty(name)) continue;
                    string stem = name.EndsWith("-32",StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith("-64",StringComparison.OrdinalIgnoreCase) ? name.Substring(0,name.Length - 3) : name;
                    if (!recognized.Contains(launcher,Library.IgnoreCase) && !File.Exists(Path.ChangeExtension(launcher,".py")) &&
                        !File.Exists(Path.Combine(root,stem + ".py"))) continue;
                    var matches = Process.GetProcessesByName(name);
                    try
                    {
                        foreach (var proc in matches)
                        {
                            string exe;
                            try { exe = proc.MainModule?.FileName; }
                            catch (Exception e) when (e is InvalidOperationException || e is System.ComponentModel.Win32Exception ||
                                e is NotSupportedException) { continue; }
                            if (exe != null && Matches(root,launcher,exe))
                                throw new IOException("检测到相关游戏仍在运行。请完全退出游戏，刷新存档后重试。\n" + exe);
                        }
                    }
                    finally { foreach (var proc in matches) proc.Dispose(); }
                }
            }
        }
    }
}
