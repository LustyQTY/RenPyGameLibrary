using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace SaveManager
{
    static class SlotsTests
    {
        static void Check(bool ok,string reason) { if (!ok) throw new Exception(reason); }
        static void Reject(Action action,string reason)
        {
            try { action(); }
            catch (Exception e) when (e is InvalidOperationException || e is IOException) { return; }
            throw new Exception(reason);
        }
        public static void Run(string tempRoot)
        {
            var g = Fixtures.Create(tempRoot).First();
            var a = g.First;
            var b = g.Second;
            string root = b.Where.GameRoot;
            var engine = new SyncEngine(Path.Combine(tempRoot,"Data","Backups"));
            var app = Path.GetDirectoryName(a.Path);
            var pair = new[] {a.Where,b.Where};
            var dir = Directory.CreateDirectory(Path.Combine(a.Path,"sync")).FullName;
            foreach (var entry in a.Files) File.Copy(entry.Value.Path, Path.Combine(dir,entry.Key));
            string gui = Path.Combine(root,"game","gui.rpy");
            File.WriteAllText(gui,"define gui.file_slot_cols = 3\ndefine gui.file_slot_rows = 2\n    gui.file_slot_rows = 1\n");
            var layout = SlotLayout.Inspect(root);
            Check(layout.Size == 6 && !layout.Custom,"desktop slot dimensions");
            File.AppendAllText(gui,"define config.linear_saves_page_size = 6");
            Check(SlotLayout.Inspect(root).Custom,"custom naming guard");
            foreach (string text in new[] { "0","-1","1.2","02","2-1","../../evil","1e1","99999999999999999999","" })
                Reject(() => SlotEditor.Number(text),"accepted number " + text);
            Check(SlotEditor.Name("quick-1-LT45.save",9,1) == "9-1-LT45.save","preserve engine suffix");
            Reject(() => SlotEditor.Name("abc.save",1,2),"unknown name");
            var library = Library.Read(pair,app,CancellationToken.None,null).Single();
            a = library.First; b = library.Second;
            var mirrors = SlotEditor.Mirrors(a,b);
            Check(mirrors.Length == 1 && library.Count == 12,"avoid counting mirrors as new slots");
            var slots = Library.Compare(a,b);
            var first = slots.Single(s => s.Id == "1-1");
            var occupied = slots.Single(s => s.Id == "1-6");
            var suggested = SlotEditor.Suggest(first,6,a,b,a.Mirror);
            Check(suggested.Page == 2 && suggested.Position == 1,"first gap");
            Reject(() => SlotEditor.Plan(first,a,b,SlotAction.Move,true,true,true,1,1),"same slot");
            Reject(() => SlotEditor.Plan(first,a,b,SlotAction.Copy,true,true,true,1,7,layout),"beyond layout");
            Reject(() => SlotEditor.Plan(first,a,b,SlotAction.Copy,true,true,false,1,6,SlotLayout.Inspect(root)),"nonstandard slot convention");
            Reject(() => SlotEditor.Plan(occupied,a,b,SlotAction.Move,true,true,true,2,4),"move must not discard conflicting originals");
            Reject(() => SlotEditor.Plan(first,a,b,SlotAction.Delete,true,false,false),"empty selection");
            Reject(() => SlotEditor.Plan(first,a,b,SlotAction.Move,true,false,true,2,1),"move source omitted");
            var originalA = occupied.A.Hash; var originalB = occupied.B.Hash;
            var data = SlotEditor.Plan(first,a,b,SlotAction.Copy,true,true,true,1,6,mirrors:mirrors);
            Check(data.Replaced == 3 && data.Deleted == 0,"overwrite count");
            var operation = engine.EditSlots(data.Files,"覆盖冲突");
            Check(data.Files.All(f => SaveReader.Read(f.To).Hash == first.A.Hash),"replaced");
            engine.Undo(operation.Id);
            Check(SaveReader.Read(occupied.A.Path).Hash == originalA && SaveReader.Read(occupied.B.Path).Hash == originalB,
                "restore both original versions");
            var move = SlotEditor.Plan(first,a,b,SlotAction.Move,true,true,true,2,4,mirrors:mirrors);
            Check(move.Deleted == 3 && move.Added == 3,"all three locations");
            var moved = engine.EditSlots(move.Files,"move");
            Check(!File.Exists(first.A.Path) && !File.Exists(first.B.Path) && !File.Exists(Path.Combine(dir,first.Name)),"old slot removed");
            engine.Undo(moved.Id);
            var remove = SlotEditor.Plan(first,a,b,SlotAction.Delete,true,false,true);
            var removed = engine.EditSlots(remove.Files,"只删 B");
            Check(File.Exists(first.A.Path) && !File.Exists(first.B.Path) && File.Exists(Path.Combine(dir,first.Name)),"scope");
            engine.Undo(removed.Id);
            var other = SlotEditor.Plan(first,a,b,SlotAction.Delete,true,false,false,mirrors:mirrors);
            Check(other.Deleted == 1 && other.Files.Single().To == Path.Combine(dir,first.Name),"mirror only");
            var file = Path.Combine(dir,first.Name);
            File.Copy(occupied.A.Path,file,true);
            Reject(() => engine.EditSlots(move.Files,"outdated"),"stale mirror");
            Check(File.Exists(first.A.Path) && File.Exists(first.B.Path),"stale plan preflight");
            var candidate = new GameLaunch { Shelf = b, Exe = Path.Combine(root,"demo.exe") };
            var alternate = new GameLaunch { Shelf = b, Exe = Path.Combine(root,"demo-32.exe") };
            var third = new GameLaunch { Shelf = b, Exe = Path.Combine(root,"other.exe") };
            var list = new System.Collections.Generic.List<GameLaunch>{candidate,alternate};
            Check(GameLaunch.Best(list,null) == candidate && GameLaunch.Best(list,alternate.Exe) == alternate,"architecture selection");
            list.Add(third);
            Check(GameLaunch.Best(list,null) == null && GameLaunch.Best(list,"missing.exe") == null,"no implicit launch fallback");
            Reject(() => third.Start(true),"unrecognized program");
            Console.WriteLine("Slot bounds, custom naming, conflict, rollback, extra copies, stale plans and candidate selection passed.");
        }
    }
}
