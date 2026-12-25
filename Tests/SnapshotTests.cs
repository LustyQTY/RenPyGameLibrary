using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace SaveManager
{
    static class SnapshotTests
    {
        static void Check(bool ok,string reason) { if (!ok) throw new Exception(reason); }
        static void MustFail(Action action, string reason)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is InvalidOperationException)
            { return; }
            throw new Exception(reason);
        }

        public static void Run(string tempRoot)
        {
            var g = Fixtures.Create(tempRoot).First();
            var a = g.First;
            var b = g.Second;
            var conflict = Library.Compare(a,b).First(s => s.State == Status.Conflict);
            var root = Path.Combine(tempRoot,"Data","Snapshots");
            var store = new SnapshotStore(root);
            var engine = new SyncEngine(Path.Combine(tempRoot,"Data","Backups"));
            var first = store.Create(g.Name,"更新前 / 第三章",a,b);
            Check(first.Parts.Count == 2 && first.Parts.Sum(x => x.Files.Count) == 20,"all files");
            var keep = store.Create(g.Name,"存档点 B",a,b,conflict.B);
            var records = new SnapshotStore(root).List();
            Check(records.Count == 2 && records.All(x => x.Problem == null),"read back");
            var one = records.Single(s => s.Favorite);
            Check(one.Parts.Single().Side == "B" && one.Parts.Single().Files.Count == 1,"favorited correct side");
            var s1 = store.Open(first,first.Parts[0]);
            var s2 = store.Open(first,first.Parts[1]);
            Check(s1.Files[conflict.Name].Hash != s2.Files[conflict.Name].Hash,"retain conflict");
            Check(s1.Files[conflict.Name].ModifiedTime == conflict.A.ModifiedTime,"retain file timestamp");
            var copy = store.Open(one,one.Parts.Single());
            var c = copy.Files.Single().Value;
            Check(c.Hash == conflict.B.Hash,"favorite mismatch");
            var renamed=store.Rename(one,"  观景台  ");
            Check(renamed.Label=="观景台" && renamed.UtcTicks==one.UtcTicks &&
                renamed.Id==one.Id && store.List().Single(s=>s.Favorite).Label=="观景台","rename");
            MustFail(()=>store.SetRemoved(one,true),"stale record removal");
            MustFail(()=>store.DeleteRemoved(renamed),"delete active");
            var hidden=store.SetRemoved(renamed,true);
            Check(store.List().Count==1 && hidden.Removed && !File.Exists(c.Path),"hide favorite");
            MustFail(()=>store.Open(hidden,hidden.Parts.Single()),"removed restore source");
            var restart=new SnapshotStore(root);
            var back=restart.SetRemoved(restart.List(true).Single(),false);
            Check(!back.Removed && back.Label=="观景台" && SaveReader.Read(c.Path).Hash==c.Hash,"restore favorite");
            var both=store.SetRemoved(first,true);
            var restored=restart.SetRemoved(both,false);
            Check(store.Open(restored,restored.Parts.First()).Files[conflict.Name].Hash==conflict.A.Hash &&
                  store.Open(restored,restored.Parts.Last()).Files[conflict.Name].Hash==conflict.B.Hash,"restore both parts");
            var demo=store.Create(g.Name,"路线档",a,null,conflict.A,true);
            var route=store.SetRemoved(demo,true);
            var removedDir=store.Folder(route.Id,"A",true);
            var sourceCopy=Path.Combine(removedDir,conflict.Name);
            string extra=Path.Combine(removedDir,"extra.txt");
            File.WriteAllText(extra,"preserve");
            MustFail(()=>store.DeleteRemoved(route),"unexpected file");
            Check(File.Exists(extra) && File.Exists(sourceCopy),"blocked delete preserved files");
            File.Move(extra,Path.Combine(tempRoot,"extra.txt"));
            File.Copy(conflict.B.Path,sourceCopy,true);
            MustFail(()=>store.DeleteRemoved(route),"altered contents");
            File.Copy(conflict.A.Path,sourceCopy,true);
            using(var locked=File.Open(sourceCopy,FileMode.Open,FileAccess.Read,FileShare.None))
                MustFail(()=>store.DeleteRemoved(route),"locked file");
            var recovered=restart.SetRemoved(route,false);
            Check(recovered.Generated && recovered.Parts.Single().Generated,"route remains generated");
            restart.DeleteRemoved(store.SetRemoved(recovered,true));
            Check(!Directory.Exists(removedDir) && store.List(true).Count==0 && store.List().Count==2 &&
                SaveReader.Read(conflict.A.Path).Hash==conflict.A.Hash && SaveReader.Read(conflict.B.Path).Hash==conflict.B.Hash,
                "permanent deletion scope");
            Console.WriteLine("Archive rename, stale guard, remove, undo, restart, both sides, generated, guarded permanent removal passed.");
            var paths = new[] { copy.Path, root, tempRoot };
            Check(!Discovery.Find(null,paths,false,CancellationToken.None,null).Any(x => x.Path.StartsWith(root)), "snapshot reindexed");
            var additional = Path.Combine(a.Path,"added-LT1.save");
            File.Copy(conflict.A.Path,additional);
            MustFail(() => store.Create(g.Name,"列表不完整",a,b),"new files since scan");
            File.Move(additional,Path.Combine(tempRoot,"additional.bak"));

            File.Copy(conflict.A.Path,conflict.B.Path,true);
            var current = Library.Read(new[] { b.Where },Path.GetDirectoryName(a.Path),CancellationToken.None,null)
                .Single().Shelves.Single(x => x.Path == b.Path);
            var diff = Library.Compare(copy,current);
            var selected = diff.Single(s => s.A != null);
            Check(selected.State == Status.Conflict && selected.Choose(Mode.Missing) == Direction.Skip, "must opt into overwrite");
            Check(selected.Choose(Mode.FromB) == Direction.Skip && !diff.Where(s => s.A == null).Any(s => s.CanCopy),
                "no reverse plans");
            MustFail(() => selected.Plan(Direction.ToA,copy,current),"reverse plan");
            MustFail(() => selected.Plan(Direction.ToB,copy,a),"wrong live destination");
            var plan = selected.Plan(Direction.ToB,copy,current);
            var restore = engine.Apply(new[]{plan},"恢复测试");
            Check(SaveReader.Read(conflict.B.Path).Hash == c.Hash,"restore");
            engine.Undo(restore.Id);
            Check(SaveReader.Read(conflict.B.Path).Hash == conflict.A.Hash,"undo restoration");
            Check(SaveReader.Read(c.Path).Hash == c.Hash,"archive immutable");

            var fresh = new Shelf { Where = new Location { Path = Path.Combine(tempRoot,"new-saves") }};
            var missing = Library.Compare(s1,fresh);
            var all = engine.Apply(missing.Select(x => x.Plan(x.Choose(Mode.Missing),s1,fresh)),"新目录");
            Check(Directory.GetFiles(fresh.Path,"*.save").Length == a.Files.Count,"restore into new version");
            engine.Undo(all.Id);
            Check(!Directory.GetFiles(fresh.Path,"*.save").Any(),"undo migrated saves");
            fresh.Problem = "读取异常";
            Check(Library.Compare(s1,fresh).All(x => !x.CanCopy),"partial directory must not be writable");
            var unsafePart = new SnapshotPart { Side = "A" };
            unsafePart.Files.Add(@"..\X.save", c.Hash);
            MustFail(() => store.Open(first,unsafePart),"path traversal");
            MustFail(() => store.Folder(@"..\other"),"bad snapshot id");
            File.Copy(conflict.A.Path,c.Path,true);
            MustFail(() => store.Open(one,one.Parts.Single()),"changed snapshot");
            File.WriteAllText(Path.Combine(store.Folder(keep.Id),"index.json"),"broken");
            Check(store.List().Count(i => i.Problem != null) == 1,"damaged index visibility");
            MustFail(() => store.Create(g.Name,"旧状态",a,b,conflict.B),"stale source");
            Check(store.List().Count(i => i.Problem == null) == 1,"failed snapshot must never publish");
            Console.WriteLine("Full and single snapshots, restore, undo, mismatched data, tamper and path checks passed.");
        }
    }
}
