using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace SaveManager
{
    static class DiscoveryTests
    {
        static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception(what);
        }

        // Minimal headers only. There is no code or entry point in these test files.
        static string Exe(string root, string name, bool x86, bool nativeMarker = false)
        {
            string path = Path.Combine(root, name + ".exe");
            using var writer = new BinaryWriter(File.Create(path));
            writer.BaseStream.SetLength(512);
            writer.Write((ushort)0x5a4d);
            writer.BaseStream.Position = 0x3c;
            writer.Write(128);
            writer.BaseStream.Position = 128;
            writer.Write(0x4550);
            writer.Write((ushort)(x86 ? 0x14c : 0x8664));
            writer.BaseStream.Position = 128 + 22;
            writer.Write((ushort)2);
            writer.Write((ushort)(x86 ? 0x10b : 0x20b));
            if (nativeMarker) writer.Write(Encoding.Unicode.GetBytes("librenpython.dll"));
            return path;
        }

        public static void Run(string tempRoot)
        {
            string Dir(string path) => Directory.CreateDirectory(Path.Combine(tempRoot, path)).FullName;
            void Save(string path) => File.WriteAllText(Path.Combine(Dir(path), "1-1-LT1.save"), "test");
            var app = Dir(@"Roaming\RenPy");
            var library = Dir(@"库\Game");
            Dir(@"库\Renpy");
            Save(@"Roaming\RenPy\Demo-1234567890");
            Save(@"Roaming\RenPy\Demo-1234567890\sync");
            Save(@"Roaming\RenPy\backups\Demo\game\saves");
            Save(@"Roaming\RenPy\tokens");
            Save(@"Roaming\RenPy\sync");
            Save(@"库\Game\目录\Demo-1.0-pc\game\saves");
            Save(@"库\Game\backups\Old\game\saves");
            var original = Dir(@"库\Game\目录\Demo-1.0-pc\game");
            var newer = Dir(@"库\Game\Demo-2.1-pc\game");
            Dir(@"库\Game\Demo-2.1-pc\renpy");
            File.WriteAllText(Path.Combine(original, "options.rpy"),
                "# define config.name = \"ignored\"\n" +
                "define config.name = _(\"Ren'Py 演示\")  # title\n" +
                "define config.version = '一'\n" +
                "define config.save_directory = u\"Demo-1234567890\"\n");
            File.WriteAllText(Path.Combine(newer, "options.rpy"),
                "define config.save_directory = \"..\\bad\"\n" +
                "define config.save_directory = 'stale'\n" +
                "define config.save_directory = 'Demo-' + str(123)\n");
            var loose = Dir("散档");
            Save("散档");
            var roots = new[] { library, original, Path.Combine(original, "saves"),
                newer, loose, loose + "\\", Path.Combine(app, @"Demo-1234567890\sync"), null, "Z:\\missing" };
            var all = Discovery.Find(app, roots, false, CancellationToken.None, null);
            Check(all.Count == 4, "duplicates or leaked directories: " + string.Join(", ", all.Select(x => x.Path)));
            var roaming = all.Single(x => x.IsAppData);
            Check(roaming.SaveId == "Demo-1234567890" && roaming.GameTitle == "Demo", "appdata");
            var game = all.Single(x => x.Path == Path.Combine(original, "saves"));
            Check(game.SaveId == roaming.SaveId && game.GameTitle == "Ren'Py 演示" && game.Version == "一", "metadata");
            var empty = all.Single(x => x.Path == Path.Combine(newer, "saves"));
            Check(empty.SaveId == null && empty.Version == "2.1" && empty.GameTitle == "Demo" &&
                !Directory.Exists(empty.Path), "empty game destination or dynamic expression");
            Check(all.Single(x => x.Path == loose).GameRoot == null, "loose saves");
            Check(!Discovery.Find(null,new[] {loose},false,CancellationToken.None,null,Array.Empty<string>()).Any(),
                "default library root must not include loose saves");
            Check(Discovery.Find(null, new[] { library }, false, CancellationToken.None, null).Count == 2,
                "Game and Renpy sibling directories must not hide installations");
            Check(Discovery.Find(null, new[] { Dir("库") }, false, CancellationToken.None, null).Count == 2,
                "Selecting the containing folder must not hide the game library");

            // Full-disk and library scans do not promote unrelated .save files to games.
            var other = Dir(@"自动发现\Other\game\saves");
            File.WriteAllText(Path.Combine(other, "world.save"), "not a Ren'Py slot");
            var packed = Dir(@"自动发现\Demo-Chapter_4-pc-20261118");
            Dir(@"自动发现\Demo-Chapter_4-pc-20261118\renpy");
            var packedGame = Dir(@"自动发现\Demo-Chapter_4-pc-20261118\game");
            File.WriteAllText(Path.Combine(packedGame, "archive.rpa"), "");
            Check(Discovery.Find(null, new[] { Dir("自动发现") }, false, CancellationToken.None, null,
                Array.Empty<string>()).Single().GameRoot == packed, "library did not distinguish an unrelated .save");
            var target = Discovery.Find(null, new[] { packed }, false, CancellationToken.None, null).Single();
            Check(target.GameRoot == packed && target.GameTitle == "Demo" && target.Version == "Chapter_4" &&
                !Directory.Exists(target.Path), "packed version without local saves");

            string portable = Dir(@"移动库\Ren'Py Data\Demo-1234567890");
            Save(@"移动库\Ren'Py Data\Demo-1234567890");
            Save(@"移动库\Ren'Py Data\Demo-1234567890\sync");
            Save(@"移动库\Ren'Py Data\backups\Other");
            File.WriteAllText(Path.Combine(Dir(@"移动库\Ren'Py Data\Misc"), "file.save"), "unrelated");
            var mobile = Discovery.Find(null, new[] { Dir("移动库"), portable, Path.Combine(portable, "sync") },
                false, CancellationToken.None, null).Single();
            Check(mobile.IsPortable && !mobile.IsAppData && mobile.Path == portable &&
                mobile.SaveId == roaming.SaveId, "portable location must exclude sync copies and backups");
            Check(Discovery.Find(null, new[] { portable }, false, CancellationToken.None, null).Single().IsPortable,
                "direct selection of portable saves");

            foreach (var name in new[] { "Snapshots", "BACKUPS", "SNAPSH~1" })
            {
                var bucket = Path.Combine("管理器", "Data", name);
                var archived = Path.Combine(bucket, "old", "game", "saves");
                Save(bucket);
                Save(archived);
                Save(Path.Combine(bucket, "Ren'Py Data", "Demo"));
                var folders = new[] { Dir("管理器"), Dir(bucket), Dir(archived), Dir(archived).ToLowerInvariant(),
                    Path.Combine(Dir(bucket), "..", name, "old"), Dir(Path.Combine(bucket, "Ren'Py Data")) };
                Check(!Discovery.Find(null, folders, false, CancellationToken.None, null).Any(),
                    "archived data reachable via a manually added root: " + name);
                Check(!Discovery.Find(Dir(bucket), Array.Empty<string>(), false, CancellationToken.None, null).Any(),
                    "archive folder accepted as AppData");
            }

            string Installed(string relative)
            {
                var path = Dir(relative);
                Dir(Path.Combine(relative, "game"));
                Dir(Path.Combine(relative, "renpy"));
                foreach (string arch in new[] { "py3-windows-x86_64", "windows-i686" })
                    File.WriteAllText(Path.Combine(Dir(Path.Combine(relative, "lib", arch)), "librenpython.dll"), "");
                return path;
            }
            bool only32 = !Environment.Is64BitOperatingSystem;
            var install = Installed(@"中文 下载\steamapps\common\未运行的新版本");
            var main = Exe(install, "天空 物语", only32);
            var second = Exe(install, "天空 物语-32", true);
            File.WriteAllText(Path.Combine(install, "天空 物语.py"), "    import renpy.bootstrap\n");
            foreach (string name in new[] { "renpy", "setup", "unins000", "GameUpdater",
                "剧情补丁", "DemoTools", "Game-Patch", "pythonw", "RenPySaveManager" })
            {
                Exe(install, name, only32, true);
                File.WriteAllText(Path.Combine(install, name + ".py"), "import renpy.main\n");
            }
            Exe(install, "Other", only32);
            Exe(install, "Unknown", only32, true);
            File.WriteAllText(Path.Combine(install, "Unknown.py"), "# import renpy.bootstrap\n");
            File.WriteAllText(Path.Combine(install, "Invalid.exe"), "not PE");
            File.WriteAllText(Path.Combine(install, "Invalid.py"), "import renpy.bootstrap\n");
            var fresh = Discovery.Find(null, new[] { Dir("中文 下载") }, false,
                CancellationToken.None, null, Array.Empty<string>()).Single();
            Check(!Directory.Exists(fresh.Path) && fresh.GameTitle == "天空 物语" && fresh.SaveId == null &&
                fresh.Launchers.SequenceEqual(new[] { main, second }), "native launcher order or installer filtering");
            Directory.CreateDirectory(fresh.Path);
            Check(Discovery.Find(null, new[] { install }, false, CancellationToken.None, null).Single()
                .Launchers.SequenceEqual(fresh.Launchers), "empty saves directory");
            File.WriteAllText(main, "changed");
            Check(Discovery.FindLaunchers(install).Single() == second, "launcher must be rechecked");

            var alternate = Installed(@"自定义库\Game 2");
            var old = Exe(alternate, "Story", only32);
            File.WriteAllText(Path.Combine(alternate, "Story.py"), "renpy.main.main()\n");
            Check(Discovery.FindLaunchers(alternate).Single() == old, "renpy.main launcher");
            var bare = Installed(@"自定义库\Story-2.0-pc");
            var native = Exe(bare, "Story", only32, true);
            Check(Discovery.FindLaunchers(bare).Single() == native, "embedded runtime marker");
            foreach (var protectedRoot in new[] { @"renpy-8.3.7-sdk", @"管理器\Data\Snapshots\old\Game" })
            {
                var path = Installed(protectedRoot);
                Exe(path, "Story", only32, true);
                Check(!Discovery.FindLaunchers(path).Any(), "archive or SDK must not be launchable");
            }
            var cancel = new CancellationTokenSource();
            bool cancelled = false;
            try { Discovery.Find(app, roots, false, cancel.Token, _ => cancel.Cancel()); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "cancel scan");
        }
    }
}
