using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Collections.Generic;

namespace SaveManager
{
    static class CoreTests
    {
        static void Check(bool result, string what)
        {
            if (!result) throw new Exception(what);
        }
        public static void Run(string tempRoot)
        {
            var artificial = new Shelf();
            foreach (var id in new[] { "auto-10", "2-12", "quick-10", "route-B", "10-1", "1-2", "1-10", "quit_save",
                "auto-9", "quick-1", "2-1", "1-1", "1-9", "1-2147483648", "route-A", "auto-2" })
                artificial.Files.Add(id + "-LT1.save",new SaveEntry { Hash = "hash", Time = new DateTime(2026,12,19) });
            artificial.Files.Add("1-2-LT2.save",new SaveEntry { Hash = "other", Time = new DateTime(2026,12,19) });
            var natural = Library.Compare(artificial,null);
            Check(string.Join(",",natural.Select(s => s.Id)) ==
                "1-1,1-2,1-2,1-9,1-10,1-2147483648,2-1,2-12,10-1,auto-2,auto-9,auto-10,quick-1,quick-10,quit_save,route-A,route-B",
                "numeric pages, positions, special slots and custom files");
            Check(natural[1].Name == "1-2-LT1.save" && natural[2].Name == "1-2-LT2.save" &&
                Library.Ordered(natural.AsEnumerable().Reverse(),SlotSort.Newest).SequenceEqual(natural) &&
                Library.Ordered(natural.AsEnumerable().Reverse(),SlotSort.Oldest).SequenceEqual(natural),
                "deterministic order for equal timestamps and multiple engine suffixes");
            var list = Fixtures.Create(tempRoot);
            var g = list.First();
            var a = g.First;
            var b = g.Second;
            var slots = Library.Compare(a,b);
            var activeRoots = GameActivity.AffectedRoots(list.SelectMany(x => x.Shelves),new[] {a.Path});
            Check(activeRoots.Single() == b.Where.GameRoot,"check matching game when writing to AppData");
            Check(GameActivity.Matches(@"E:\Foo",@"E:\Foo\Foo.exe",@"E:\Foo\lib\windows-i686\Foo.exe") &&
                !GameActivity.Matches(@"E:\Foo",@"E:\Foo\Foo.exe",@"E:\Other\Foo.exe"),"launcher matching");
            GameActivity.Check(activeRoots);
            var running = System.Diagnostics.Process.GetCurrentProcess();
            string processFolder = Path.GetDirectoryName(running.MainModule.FileName);
            if (Library.IgnoreCase.Equals(processFolder,Path.GetDirectoryName(tempRoot)))
            {
                Directory.CreateDirectory(Path.Combine(processFolder,"lib"));
                var py = Path.ChangeExtension(running.MainModule.FileName,".py");
                if (!File.Exists(py)) File.WriteAllText(py,"# fixture only");
                bool blocked = false;
                try { GameActivity.Check(new[] { processFolder }); }
                catch (IOException e) { blocked = e.Message.Contains("运行"); }
                Check(blocked,"active game detection");
            }
            Check(list.Count == 4 && g.Count == 12 && g.Shelves.Count == 2,"grouping");
            var loose = Directory.CreateDirectory(Path.Combine(tempRoot,"loose")).FullName;
            var sample = a.Files.First();
            File.Copy(sample.Value.Path, Path.Combine(loose,sample.Key));
            var separate = Library.Read(new[] { a.Where, new Location {Path=loose,GameTitle="mixed"} },
                Path.GetDirectoryName(a.Path),CancellationToken.None,null);
            Check(separate.Count == 2, "Loose saves must not automatically pair with games");
            Check(slots.Count(x => x.State == Status.Equal) == 6 && slots.Count(x => x.State == Status.Conflict) == 2,"diff");
            Check(slots.Count(x => x.Choose(Mode.Missing) != Direction.Skip) == 4,"missing");
            Check(slots.Count(x => x.Choose(Mode.FromA) == Direction.ToB) == 4,"one way");
            var planned = slots.Where(x => x.CanCopy).Select(s => s.Plan(s.Choose(Mode.Newest),a,b)).ToArray();
            Check(planned.Length == 6 && planned.Count(p => p.TargetHash != null) == 2, "newest");
            var store = new SyncEngine(Path.Combine(tempRoot,"Backups"));
            var batch = store.Apply(planned,"测试 1");
            List<Slot> Recheck()
            {
                var game = Library.Read(new[] { a.Where,b.Where },Path.GetDirectoryName(a.Path), CancellationToken.None,null).Single();
                return Library.Compare(game.First,game.Second);
            }
            Check(Recheck().All(x => x.State == Status.Equal),"sync");
            store.Undo(batch.Id);
            Check(Recheck().Count(x => x.Different) == 6,"undo");
            var mixed = slots.First(s => s.State == Status.Conflict);
            mixed.A.HasEmbeddedTime = false;
            Check(mixed.Choose(Mode.Newest) == Direction.Skip,"mixed time sources");
            mixed.A.HasEmbeddedTime = true;
            mixed.A.Time = mixed.B.Time.AddMilliseconds(18);
            Check(mixed.Choose(Mode.Newest) == Direction.Skip,"subsecond conflict");
            mixed.A.Time = mixed.B.Time;
            Check(mixed.Choose(Mode.Newest) == Direction.Skip,"tied time");
            mixed.A.Error = "损坏";
            Check(mixed.Choose(Mode.FromB) == Direction.Skip,"bad save");
            mixed.A.Error = "";
            var v2 = Directory.CreateDirectory(Path.Combine(tempRoot,@"Games\New-2.0.0-pc\game")).FullName;
            File.WriteAllText(Path.Combine(v2,"options.rpy"), "define config.save_directory = \"NewVersion-1234567890\"");
            Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(v2),"renpy"));
            var other = Discovery.Find("", new[] { v2 }, false, CancellationToken.None,null).Single();
            var empty = new Shelf { Where = other };
            var migration = Library.Compare(a,empty).Select(s => s.Plan(Direction.ToB,a,empty)).ToArray();
            var copied = store.Apply(migration,"跨版本");
            Check(Directory.GetFiles(other.Path,"*.save").Length == a.Files.Count,"new version migration");
            store.Undo(copied.Id);
            Check(!Directory.GetFiles(other.Path,"*.save").Any(),"new version undo");
            var prefs = new Preferences { Selected = g.Key, Hotkey = true };
            prefs.Pairs.Add(g.Key,new[]{a.Path,b.Path});
            var config = Path.Combine(tempRoot,"settings.json");
            prefs.Save(config);
            prefs.Save(config);
            Check(Preferences.Load(config).Pairs[g.Key].SequenceEqual(prefs.Pairs[g.Key]),"preferences");
            File.WriteAllText(config,"corrupt");
            var recovered = Preferences.Load(config);
            Check(recovered.LoadFailed,"invalid setting detected");
            recovered.Save(config);
            Check(File.ReadAllText(Directory.GetFiles(tempRoot,"*.unreadable").Single()) == "corrupt","preserve settings");
            Console.WriteLine("Grouped, compared, migrated to empty game/saves, undid and restored.");
            if (Environment.GetEnvironmentVariable("CHECK_LOCAL_SAVES") != "1") return;
            var installed = Path.Combine(Environment.CurrentDirectory,@"SaveManager\Data");
            var history = new SyncEngine(Path.Combine(installed,"Backups")).History();
            Console.WriteLine($"Pre-existing backup history (read only) = {history.Count}, errors = {history.Count(h => h.Problem != null)}");
            Check(!Preferences.Load(Path.Combine(installed,"settings.json")).LoadFailed,"existing settings");
            var app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"RenPy");
            var locations = Discovery.Find(app,Discovery.DefaultRoots(Environment.CurrentDirectory),false,CancellationToken.None,null,Array.Empty<string>());
            var real = Library.Read(locations,app,CancellationToken.None,null);
            foreach (var item in real)
            {
                var rows = Library.Compare(item.First,item.Second);
                var pageView = ManualPages.Build(rows,item.First,item.Second);
                Console.WriteLine("   " + (pageView.Problem ?? $"Manual page size={pageView.Size}, estimated={pageView.Estimated}, used on page 1={pageView.Count(1)}"));
                var counts = string.Join(", ",rows.GroupBy(s => s.State).Select(group => $"{group.Key}={group.Count()}"));
                Console.WriteLine($"{item.Name} | locations={item.Shelves.Count} | slots={item.Count} | {counts}");
                Console.WriteLine("   " + string.Join(" | ",rows.GroupBy(s => s.Kind).Select(group =>
                    group.Key + " " + string.Join(", ",group.Select(s => s.Id)))));
                var choices = GameLaunch.Choices(item.Shelves);
                Console.WriteLine("   " + string.Join(", ",choices.Select(x => x.Name)) + "  selected=" +
                    (GameLaunch.Best(choices,null)?.Name ?? "(none)") +
                    "  sync copies=" + item.Shelves.Sum(x => x.Mirror?.Files.Count ?? 0));
            }
            var files = real.SelectMany(i => i.Shelves).SelectMany(s => s.Files.Values).ToArray();
            Console.WriteLine($"Read-only: {files.Length} saves, previews={files.Count(e => SaveReader.Preview(e.Path,480) != null)}, errors={files.Count(e => e.Error.Length > 0)}");
        }
    }
}

