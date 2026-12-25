using System;
using System.IO;
using System.Linq;

namespace SaveManager
{
    static class OccupiedTests
    {
        static void Check(bool ok,string what) { if (!ok) throw new Exception(what); }
        static void Reject(Action action,string what)
        {
            try { action(); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Expected rejection of " + what);
        }

        public static void Run(string root)
        {
            var games = Fixtures.Create(root);
            var a = games[0].First;
            var b = games[0].Second;
            var slots = Library.Compare(a,b);
            Slot Get(string id) => slots.Single(s => s.Id == id);
            var src = Get("1-3"); // Only A
            var dst = Get("1-2"); // Only B
            var same = Get("1-1"); // A and B
            var conflict = Get("1-4");
            var both = new[] {a,b};
            var edits = new SyncEngine(Path.Combine(root,"Backups"));
            var pair = new OccupiedDrop(src,dst,a,b);
            Reject(() => pair.Plan(false,null,dst.B,both),"unselected source");
            Reject(() => pair.Plan(false,src.A,same.B,both),"unrelated preview");
            Reject(() => pair.Plan(false,src.A,dst.B,new[] {a}),"no selected occupied target");
            Reject(() => pair.Plan(true,src.A,dst.B,new[] {b}),"swap without source");
            Reject(() => pair.Plan(true,src.A,dst.B,new[] {a,b,games[1].First}),"unrelated directory");
            Check(OccupiedDrop.Issue(src,src) != null && OccupiedDrop.Issue(src,new Slot { Name = "1-4-LT44.save" }) != null,
                "same slot or mismatched LT");
            var old = src.A.Hash;
            var other = dst.B.Hash;
            var swap = pair.Plan(true,src.A,dst.B,both);
            Check(swap.Added == 2 && swap.Replaced == 2 && swap.Deleted == 0,"mixed roots swap");
            PairGuard.Verify(pair.Involved(swap),src.Name,dst.Name);
            var batch = edits.SwapSlots(swap.Files,"swap");
            foreach (var loc in both)
            {
                Check(SaveReader.Read(Path.Combine(loc.Path,src.Name)).Hash == other &&
                    SaveReader.Read(Path.Combine(loc.Path,dst.Name)).Hash == old,"resolve split origins");
            }
            edits.Undo(batch.Id);
            Check(!File.Exists(Path.Combine(b.Path,src.Name)) && !File.Exists(Path.Combine(a.Path,dst.Name)) &&
                SaveReader.Read(src.A.Path).Hash == old && SaveReader.Read(dst.B.Path).Hash == other,"undo split origins");

            var overwrite = pair.Plan(false,src.A,dst.B,new[] {b});
            Check(overwrite.Files.Count == 1 && pair.Involved(overwrite).Length == 2,"include source for guard");
            PairGuard.Verify(pair.Involved(overwrite),src.Name,dst.Name);
            batch = edits.OverwriteSlots(overwrite.Files,"overwrite");
            Check(SaveReader.Read(src.A.Path).Hash == old && SaveReader.Read(dst.B.Path).Hash == old &&
                !File.Exists(Path.Combine(a.Path,dst.Name)),"overwrite scope");
            edits.Undo(batch.Id);

            var existing = new OccupiedDrop(same,conflict,a,b);
            Reject(() => existing.Plan(false,same.A,conflict.B,both),"no silent third copy overwrite");
            var selected = existing.Plan(true,same.A,conflict.B,new[] {b});
            Check(selected.Files.All(f => Path.GetDirectoryName(f.From) == b.Path && Path.GetDirectoryName(f.To) == b.Path),
                "selected equivalent copy");
            var conflictHash = conflict.A.Hash;
            var unselected = same.A.Hash;
            batch = edits.SwapSlots(selected.Files,"choose B only");
            Check(SaveReader.Read(same.A.Path).Hash == unselected && SaveReader.Read(conflict.A.Path).Hash == conflictHash,
                "keep both A originals");
            edits.Undo(batch.Id);
            var incoming = new OccupiedDrop(conflict,same,a,b);
            Reject(() => incoming.Plan(true,conflict.A,same.B,both),"different source in B");
            var quick = Get("quick-2");
            var auto = Get("auto-2");
            var nonManual = new OccupiedDrop(quick,auto,a,b);
            var plan = nonManual.Plan(true,quick.B,auto.A,both);
            PairGuard.Verify(nonManual.Involved(plan),quick.Name,auto.Name);
            batch = edits.SwapSlots(plan.Files,"quick and auto");
            Check(SaveReader.Read(quick.A.Path).Hash == auto.A.Hash && SaveReader.Read(auto.B.Path).Hash == quick.B.Hash,
                "standard numbered auto and quick slots");
            edits.Undo(batch.Id);
            Check(edits.History().Count == 0,"nothing to undo");
            Console.WriteLine("Occupied drops: split folders, scope, conflicts, standard slots and undo passed.");
        }
    }
}
