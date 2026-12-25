using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace SaveManager
{
    public sealed class Location
    {
        public string Path, SaveId, GameTitle, Version, GameRoot;
        public string[] Launchers = Array.Empty<string>();
        public bool IsAppData, IsPortable;
    }

    public static class Discovery
    {
        static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        const string PortableRoot = "Ren'Py Data";
        static readonly HashSet<string> Skip = new HashSet<string>(Names)
        {
            "$Recycle.Bin", "System Volume Information", "Windows", "Windows.old", "WindowsApps",
            "ProgramData", "Recovery", "AppData", "Application Data", "Temp", "Cache", "Caches",
            "node_modules", "__pycache__", ".git", ".svn", ".venv", ".cache", ".codex", "__MACOSX",
            "backups", "tokens", "sync", "renpy-backup", "RenPySaveManager"
        };

        static IEnumerable<string> FixedDrives()
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                bool ready;
                try { ready = drive.DriveType == DriveType.Fixed && drive.IsReady; }
                catch (Exception ex) when (Inaccessible(ex)) { continue; }
                if (ready) yield return drive.Name;
            }
        }

        public static IEnumerable<string> DefaultRoots(string workspace)
        {
            var roots = new HashSet<string>(Names);
            var fixedDrives = new HashSet<string>(FixedDrives(), Names);
            bool Fixed(string path) => !string.IsNullOrEmpty(path) && path.Length > 3 &&
                fixedDrives.Contains(path.Substring(0, 3).Replace('/', '\\'));
            if (!string.IsNullOrWhiteSpace(workspace))
            {
                roots.Add(Path.Combine(workspace, "games"));
                roots.Add(Path.Combine(workspace, @"localization\work"));
                roots.Add(Path.Combine(workspace, "output"));
            }
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            roots.Add(UserPath(@"Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders",
                "{374DE290-123F-4565-9164-39C4925E467B}")); // Downloads may have been redirected.
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"itch\apps"));
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string name in new[] { "Downloads", "Games", @"Documents\Games", @"Documents\My Games", "Saved Games" })
                roots.Add(Path.Combine(home, name));
            var steam = new HashSet<string>(Names) { UserPath(@"Valve\Steam", "SteamPath") };
            foreach (string drive in fixedDrives)
            {
                foreach (string name in new[] { "Games", "Game", "游戏", "游戏库", "单机游戏", "视觉小说",
                    "Visual Novel", "Visual Novels", "GalGame", "Gal", "VN", "GOG Games",
                    @"RenPy\games", @"SteamLibrary\steamapps\common", @"Program Files\Epic Games" })
                    roots.Add(Path.Combine(drive, name));
                foreach (string name in new[] { "Steam", @"Program Files (x86)\Steam", @"Program Files\Steam" })
                    steam.Add(Path.Combine(drive, name));
            }
            foreach (string path in steam.Where(Fixed))
            {
                var client = LocalRoot(path);
                if (client == null) continue;
                roots.Add(Path.Combine(client.FullName, @"steamapps\common"));
                foreach (string sub in new[] { "steamapps", "config" })
                    AddSteamLibraries(roots, Path.Combine(client.FullName, sub));
            }
            return roots.Where(p => Fixed(p) && Directory.Exists(p));
        }

        static string UserPath(string key, string name)
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\" + key, name, null) as string; }
            catch (Exception ex) when (Inaccessible(ex)) { return null; }
        }

        // Steam's library index can point to custom folders on several drives.
        static void AddSteamLibraries(HashSet<string> roots, string folder)
        {
            try
            {
                if (LocalRoot(folder) == null) return;
                var index = new FileInfo(Path.Combine(folder, "libraryfolders.vdf"));
                if (!index.Exists || Linked(index) || index.Length > 1024 * 1024) return;
                foreach (string line in File.ReadLines(index.FullName, Encoding.UTF8))
                {
                    var match = Regex.Match(line, @"^\s*""(?:path|\d+)""\s+""([A-Za-z]:[\\/][^""]*)""");
                    if (match.Success)
                        roots.Add(Path.Combine(match.Groups[1].Value.Replace(@"\\", @"\"), @"steamapps\common"));
                }
            }
            catch (Exception ex) when (Inaccessible(ex)) { }
        }

        static bool Inaccessible(Exception ex) => ex is IOException || ex is UnauthorizedAccessException ||
            ex is SecurityException || ex is ArgumentException || ex is NotSupportedException;

        static bool Linked(FileSystemInfo item) => (item.Attributes & FileAttributes.ReparsePoint) != 0;
        static bool Sdk(string name) => name.StartsWith("renpy-", StringComparison.OrdinalIgnoreCase) &&
            name.EndsWith("-sdk", StringComparison.OrdinalIgnoreCase);

        // These folders contain archival copies, never live locations. Check every
        // ancestor of an explicitly chosen folder, including possible DOS aliases.
        static bool ArchiveRoot(DirectoryInfo dir)
        {
            var name = dir.Name;
            if (name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal))
                name = name.TrimEnd('.', ' ');
            if (!Names.Equals(name, "Snapshots") && !Names.Equals(name, "Backups") &&
                !(name.IndexOf('~') >= 0 && Regex.IsMatch(name, @"~\d+$"))) return false;
            return Names.Equals(dir.Parent?.Name.TrimEnd('.', ' '), "Data");
        }

        static DirectoryInfo LocalRoot(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                var full = Path.GetFullPath(path);
                var dir = new DirectoryInfo(Names.Equals(full, Path.GetPathRoot(full)) ? full : full.TrimEnd('\\'));
                if (dir.FullName.StartsWith(@"\\", StringComparison.Ordinal) || !dir.Exists) return null;
                for (var node = dir; node != null; node = node.Parent)
                {
                    if (Linked(node) || ArchiveRoot(node) || Sdk(node.Name)) return null;
                    if (Names.Equals(node.Name, "sync") && (Names.Equals(node.Parent?.Name, "saves") ||
                        Names.Equals(node.Parent?.Parent?.Name, PortableRoot))) return null;
                }
                return dir;
            }
            catch (Exception ex) when (Inaccessible(ex)) { return null; }
        }

        // Read literal assignments only. No game scripts, archives or compiled Python are executed.
        static readonly Regex Option = new Regex(
            @"^\s*(?:define\s+)?config\.(name|version|save_directory)\s*=\s*(?:_\(\s*)?[uU]?" +
            @"(?:""(?<value>[^""\\]{1,200})""|'(?<value>[^'\\]{1,200})')\s*\)?\s*(?:#.*)?$");
        static readonly Regex IdAssignment = new Regex(@"^\s*(?:define\s+)?config\.save_directory\s*=");
        static readonly Regex ReservedId = new Regex(@"^(?:CON|PRN|AUX|NUL|COM\d|LPT\d)(?:\.|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex VersionSuffix = new Regex(
            @"^(.+?)[ _-](v?\d+(?:\.\d+)+(?:[a-z]\d*)?|(?:chapter|ch|episode|ep)[._ -]?\d+(?:\.\d+)*)" +
            @"(?:-(?:pc|win(?:dows)?(?:32|64)?|linux|mac|android)(?:-\d{8})?)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Regex ArchitectureSuffix = new Regex(
            @"[-_ ](?:32|64|x86|x64|x86_64|i686|arm64|win32|win64)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Utility = new Regex(
            @"^(?:renpy|renpy[-_ ]?sdk|pythonw?\d*|zsync(?:make)?|renpysavemanager|sdk|unren|rpatool|launcher)$|" +
            @"(?:^|[-_. ]|(?-i:(?<=[a-z])(?=[A-Z])))(?:unins\w*|setup|install(?:er)?|updater?|patch(?:er)?|" +
            @"fix|mod|config|tools?|editor|helper|crashreporter|unren|rpatool)(?:$|[-_. \d])|" +
            @"(?:setup|unins\d+|installer|uninstall|updater|patcher|tools|crashreporter)\d*$|" +
            @"(?:补丁|更新器|安装|卸载|修复工具|修改器|解压|工具箱|汉化工具|启动器)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Bootstrap = new Regex(
            @"^\s*(?:import\s+renpy\.(?:main|bootstrap)\b|from\s+renpy(?:\.(?:main|bootstrap))?\s+import\s+(?:main|bootstrap)\b|" +
            @"renpy\.(?:main|bootstrap)(?:\.(?:main|bootstrap))?\s*\()");

        static bool Plain(FileSystemInfo item) => item.Exists && !Linked(item);
        static bool Regular(string dir, string file) => Plain(new FileInfo(Path.Combine(dir, file)));
        const int X86 = 0x14c, X64 = 0x8664, Arm64 = 0xaa64;

        // Read just the DOS/COFF headers. Never load an EXE or an engine DLL into this process.
        static int PeMachine(BinaryReader reader)
        {
            var stream = reader.BaseStream;
            if (stream.Length < 128 || reader.ReadUInt16() != 0x5a4d) return 0;
            stream.Position = 0x3c;
            int header = reader.ReadInt32();
            if (header < 64 || header > 1024 * 1024 || header > stream.Length - 26) return 0;
            stream.Position = header;
            if (reader.ReadUInt32() != 0x4550) return 0;
            int machine = reader.ReadUInt16();
            stream.Position = header + 22;
            if ((reader.ReadUInt16() & 0x2002) != 2) return 0; // executable, not a DLL
            if (reader.ReadUInt16() != (machine == X86 ? 0x10b : 0x20b)) return 0;
            return machine;
        }

        static int LauncherRank(FileInfo exe, string lib, int native)
        {
            if (!Plain(exe) || !Names.Equals(exe.Extension, ".exe")) return -1;
            string stem = Path.GetFileNameWithoutExtension(exe.Name);
            string name = ArchitectureSuffix.Replace(stem, "");
            if (name.Length == 0 || Utility.IsMatch(name) || name.Any(c => char.IsControl(c) ||
                char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)) return -1;
            var script = new FileInfo(Path.Combine(exe.DirectoryName, stem + ".py"));
            if (!script.Exists && name != stem)
                script = new FileInfo(Path.Combine(exe.DirectoryName, name + ".py"));
            if (script.Exists && (Linked(script) || script.Length > 256 * 1024 ||
                !File.ReadLines(script.FullName, Encoding.UTF8).Any(line => line.Length < 1024 && Bootstrap.IsMatch(line))))
                return -1;

            using var reader = new BinaryReader(exe.OpenRead());
            int cpu = PeMachine(reader);
            if (cpu != native && cpu != X86 && !(native == Arm64 && cpu == X64)) return -1;
            string arch = cpu == X86 ? "i686" : cpu == X64 ? "x86_64" : "arm64";
            bool runtime = false;
            foreach (string prefix in new[] { "py3-windows-", "windows-" })
            {
                string bin = Path.Combine(lib, prefix + arch);
                if (!Plain(new DirectoryInfo(bin))) continue;
                if (Regular(bin, "librenpython.dll") || (script.Exists &&
                    (Regular(bin, "pythonw.exe") || Regular(bin, "python.exe")))) { runtime = true; break; }
            }
            if (!runtime) return -1;
            if (!script.Exists)
            {
                // Some distributions omit the script. Require the matching native runtime
                // and its DLL name embedded in the Windows launcher (ANSI or UTF-16).
                reader.BaseStream.Position = 0;
                string start = Encoding.ASCII.GetString(reader.ReadBytes(512 * 1024)).Replace("\0", "");
                if (start.IndexOf("librenpython.dll", StringComparison.OrdinalIgnoreCase) < 0) return -1;
            }
            int priority = cpu == native ? 0 : cpu == X64 ? 1 : 2;
            return priority * 4 + (script.Exists ? 0 : 2) + (name == stem ? 0 : 1);
        }

        public static string[] FindLaunchers(string gameRoot)
        {
            var root = LocalRoot(gameRoot);
            if (root == null) return Array.Empty<string>();
            var candidates = new Dictionary<string, int>(Names);
            try
            {
                string lib = Path.Combine(root.FullName, "lib");
                string engine = Path.Combine(root.FullName, "renpy");
                if (!Plain(new DirectoryInfo(Path.Combine(root.FullName, "game"))) ||
                    !Plain(new DirectoryInfo(lib)) || !Plain(new DirectoryInfo(engine)) ||
                    (Regular(root.FullName, "renpy.py") && Directory.Exists(Path.Combine(root.FullName, "launcher"))))
                    return Array.Empty<string>();
                string arch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ??
                    Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE");
                int native = Names.Equals(arch, "ARM64") ? Arm64 : Environment.Is64BitOperatingSystem ? X64 : X86;
                foreach (var exe in root.EnumerateFiles("*.exe"))
                {
                    try
                    {
                        int rank = LauncherRank(exe, lib, native);
                        if (rank >= 0) candidates[exe.FullName] = rank;
                    }
                    catch (Exception ex) when (Inaccessible(ex)) { }
                }
            }
            catch (Exception ex) when (Inaccessible(ex)) { }
            return candidates.OrderBy(item => item.Value).ThenBy(item => item.Key, Names)
                .Select(item => item.Key).ToArray();
        }

        static void ReadOptions(Location loc, string gamePath)
        {
            try
            {
                var options = new FileInfo(Path.Combine(gamePath, "options.rpy"));
                if (!options.Exists || Linked(options) || options.Length > 512 * 1024) return;
                foreach (string line in File.ReadLines(options.FullName, new UTF8Encoding(false, true)))
                {
                    // An override such as None or a computed expression invalidates an older literal.
                    if (IdAssignment.IsMatch(line)) loc.SaveId = null;
                    if (line.Length > 2048) continue;
                    var match = Option.Match(line);
                    if (!match.Success) continue;
                    string value = match.Groups["value"].Value;
                    if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl)) continue;
                    switch (match.Groups[1].Value)
                    {
                        case "name": loc.GameTitle = value; break;
                        case "version": loc.Version = value; break;
                        case "save_directory":
                            if (value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                                value.Trim().TrimEnd('.') == value && !Skip.Contains(value) &&
                                !Names.Equals(value, "persistent") && !ReservedId.IsMatch(value))
                                loc.SaveId = value;
                            break;
                    }
                }
            }
            catch (Exception ex) when (Inaccessible(ex)) { /* Directory and slot matches still work. */ }
        }

        static readonly Regex RenPySlot = new Regex(@"^.+-LT\d+\.save$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static bool HasSaves(DirectoryInfo dir, bool standardOnly = false)
        {
            try
            {
                return dir.Exists && !Linked(dir) && dir.EnumerateFiles("*.save").Any(f =>
                    Names.Equals(f.Extension, ".save") && !Linked(f) && (!standardOnly || RenPySlot.IsMatch(f.Name)));
            }
            catch (Exception ex) when (Inaccessible(ex)) { return false; }
        }

        static Location NamedFolder(DirectoryInfo dir, bool portable) => new Location
        {
            IsAppData = !portable, IsPortable = portable, Path = dir.FullName, SaveId = dir.Name,
            GameTitle = Regex.Replace(dir.Name, @"-\d{9,13}$", "")
        };

        static Location GameLocation(DirectoryInfo game, string selectedRoot)
        {
            var root = game.Parent;
            if (root == null || Linked(game)) return null;
            var saves = new DirectoryInfo(Path.Combine(game.FullName, "saves"));
            if (File.Exists(saves.FullName) || (saves.Exists && Linked(saves))) return null;
            // Unplayed installations can lack game/saves. A generic game/saves/*.save
            // alone is insufficient to distinguish Ren'Py from another engine.
            if (!HasSaves(saves, true))
            {
                // A drive can contain both a Game library and a separate RenPy workspace.
                var engine = Path.Combine(root.FullName, "renpy");
                bool explicitPackage = Names.Equals(root.FullName, selectedRoot) && root.Parent != null;
                bool selected = explicitPackage || Names.Equals(game.FullName, selectedRoot) ||
                    Names.Equals(saves.FullName, selectedRoot);
                bool runtime = File.Exists(Path.Combine(engine, "vc_version.py")) ||
                    File.Exists(Path.Combine(engine, "__init__.py"));
                bool project = File.Exists(Path.Combine(game.FullName, "options.rpy")) ||
                    File.Exists(Path.Combine(game.FullName, "options.rpyc")) ||
                    File.Exists(Path.Combine(game.FullName, "script.rpy")) ||
                    File.Exists(Path.Combine(game.FullName, "script.rpyc")) ||
                    File.Exists(Path.Combine(game.FullName, "script_version.txt"));
                bool package = Directory.Exists(engine) && (project ||
                    Directory.Exists(Path.Combine(root.FullName, "lib")) ||
                    game.EnumerateFiles("*.rpa").Any() || (explicitPackage && !game.EnumerateFileSystemInfos().Any()));
                if (!runtime && !package && !(selected && (project ||
                    File.Exists(Path.Combine(saves.FullName, "persistent"))))) return null;
            }
            var match = VersionSuffix.Match(root.Name);
            var loc = new Location
            {
                Path = saves.FullName, GameRoot = root.FullName,
                GameTitle = match.Success ? match.Groups[1].Value : root.Name,
                Version = match.Success ? match.Groups[2].Value : null,
                Launchers = FindLaunchers(root.FullName)
            };
            // A renamed or generic install folder can hide the original game name.
            // Use a single unambiguous launcher stem only as a title, never as a save ID.
            if (!match.Success && loc.Launchers.Length > 0)
            {
                var stems = loc.Launchers.Select(path =>
                    ArchitectureSuffix.Replace(Path.GetFileNameWithoutExtension(path), "")).Distinct(Names).ToList();
                if (stems.Count == 1 && !Regex.IsMatch(stems[0], @"^(game|play|start|main|run)$", RegexOptions.IgnoreCase))
                    loc.GameTitle = stems[0];
            }
            ReadOptions(loc, game.FullName);
            return loc;
        }

        public static List<Location> Find(string appDataRenPy, IEnumerable<string> roots,
            bool allDrives, CancellationToken token, Action<string> progress, IEnumerable<string> explicitRoots = null)
        {
            token.ThrowIfCancellationRequested();
            var found = new Dictionary<string, Location>(Names);
            var app = LocalRoot(appDataRenPy);
            if (app != null)
            {
                progress?.Invoke(app.FullName);
                // Only the first level is live. Nested sync/ entries can be duplicate copies.
                try
                {
                    foreach (var dir in app.EnumerateDirectories())
                    {
                        token.ThrowIfCancellationRequested();
                        if (Linked(dir) || Skip.Contains(dir.Name) || ArchiveRoot(dir)) continue;
                        found[dir.FullName] = NamedFolder(dir, false);
                    }
                }
                catch (Exception ex) when (Inaccessible(ex)) { }
            }

            var timer = Stopwatch.StartNew();
            var completed = new HashSet<string>(Names);
            IEnumerable<string> paths = roots?.ToList() ?? new List<string>();
            var manual = new HashSet<string>((explicitRoots ?? paths)
                .Select(LocalRoot).Where(d => d != null).Select(d => d.FullName), Names);
            if (allDrives) paths = paths.Concat(FixedDrives());
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                DirectoryInfo top = LocalRoot(path);
                if (top == null || completed.Contains(top.FullName)) continue;
                if (app != null && (Names.Equals(top.FullName, app.FullName) ||
                    top.FullName.StartsWith(app.FullName + @"\", StringComparison.OrdinalIgnoreCase))) continue;
                var selectedRoot = manual.Contains(top.FullName) ? top.FullName : null;
                var stack = new Stack<DirectoryInfo>();
                stack.Push(top);
                while (stack.Count > 0)
                {
                    token.ThrowIfCancellationRequested();
                    var dir = stack.Pop();
                    if (timer.ElapsedMilliseconds > 160)
                    {
                        progress?.Invoke(dir.FullName);
                        timer.Restart();
                    }
                    try
                    {
                        if (Names.Equals(dir.Name, "game") || (dir == top && Names.Equals(dir.Name, "saves")
                            && Names.Equals(dir.Parent?.Name, "game")))
                        {
                            var loc = GameLocation(Names.Equals(dir.Name, "game") ? dir : dir.Parent, selectedRoot);
                            if (loc != null)
                            {
                                found[loc.Path] = loc;
                                continue;
                            }
                        }
                        // An explicitly added folder can also be a loose collection of saves.
                        if (dir == top && dir.Parent != null && selectedRoot != null &&
                            HasSaves(dir) && !found.ContainsKey(dir.FullName))
                            found[dir.FullName] = Names.Equals(dir.Parent.Name, PortableRoot) && HasSaves(dir, true)
                                ? NamedFolder(dir, true) : new Location { Path = dir.FullName, GameTitle = dir.Name };
                        bool portable = Names.Equals(dir.Name, PortableRoot);
                        foreach (var child in dir.EnumerateDirectories())
                        {
                            token.ThrowIfCancellationRequested();
                            if (Linked(child) || ArchiveRoot(child) || Skip.Contains(child.Name) ||
                                completed.Contains(child.FullName) || Names.Equals(child.FullName, app?.FullName)) continue;
                            // Ren'Py checks for this directory beside or above the game.
                            // Only immediate children named by save ID are live portable stores.
                            if (portable)
                            {
                                if (HasSaves(child, true)) found[child.FullName] = NamedFolder(child, true);
                                continue;
                            }
                            // Avoid indexing historical test installs in the local task cache.
                            if (Names.Equals(child.Name, "Codex") && Names.Equals(dir.Name, "GPT") &&
                                dir.Parent?.Parent == null) continue;
                            if (Sdk(child.Name)) continue;
                            if ((Names.Equals(child.Name, "lib") || Names.Equals(child.Name, "renpy")) &&
                                File.Exists(Path.Combine(dir.FullName, @"renpy\bootstrap.py")) &&
                                Directory.Exists(Path.Combine(dir.FullName, "game"))) continue;
                            stack.Push(child);
                        }
                    }
                    catch (Exception ex) when (Inaccessible(ex)) { /* Skip just this directory. */ }
                }
                completed.Add(top.FullName);
            }
            token.ThrowIfCancellationRequested();
            return found.Values.ToList();
        }
    }
}
