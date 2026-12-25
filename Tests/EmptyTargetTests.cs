using System;
using System.IO;
using System.Linq;

namespace SaveManager
{
    static class EmptyTargetTests
    {
        static void Check(bool ok,string reason) { if (!ok) throw new Exception(reason); }
        static void Reject(Action action,string reason)
        {
            try { action(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is IOException) { return; }
            throw new Exception(reason);
        }

        public static void Run(string root)
        {
            var game = Fixtures.Create(root).First();
            var a = game.First;
            var b = game.Second;
            var both = new[] {a,b};
            var original = Library.Compare(a,b).Single(s => s.Id == "1-1");
            var copy = SlotEditor.Plan(original,a,b,SlotAction.Copy,true,true,true,2,3);
            var move = SlotEditor.Plan(original,a,b,SlotAction.Move,true,true,true,2,3);
            EmptyTarget.Verify(both,2,3,copy);
            EmptyTarget.Verify(both,2,3,move);
            Check(EmptyTarget.Occupied(both,1,2) && !EmptyTarget.Occupied(new[] {a,null},1,2),"B-only slot");
            Check(EmptyTarget.Occupied(both,1,3) && !EmptyTarget.Occupied(both,2,3),"A-only slot");
            Reject(() => EmptyTarget.Verify(both,0,3,copy),"invalid address");
            Reject(() => EmptyTarget.Verify(both,2,4,copy),"wrong target");
            Reject(() => EmptyTarget.Verify(new[] {a},2,3,copy),"different selection");
            var wrong = SlotEditor.Plan(original,a,b,SlotAction.Move,true,true,true,2,3);
            wrong.Files.Last().To = Path.Combine(b.Path,"1-6-LT1.save");
            Reject(() => EmptyTarget.Verify(both,2,3,wrong),"unrelated deletion");
            wrong = SlotEditor.Plan(original,a,b,SlotAction.Copy,true,true,true,2,3);
            wrong.Files.Last().TargetHash = original.B.Hash;
            Reject(() => EmptyTarget.Verify(both,2,3,wrong),"overwrite plan");
            var backup = Directory.CreateDirectory(Path.Combine(root,"alternates")).FullName;
            foreach (string name in new[] { "2-3-LT1.save","02-003-lt9.SAVE","2-3.save","2-3-LT55555.save" })
            {
                b.Files.Add(name,original.B);
                Check(EmptyTarget.Occupied(both,2,3),"loaded alias " + name);
                Reject(() => EmptyTarget.Verify(both,2,3,copy),"alias loaded " + name);
                b.Files.Remove(name);
                string path = Path.Combine(b.Path,name);
                File.Copy(original.B.Path,path);
                Reject(() => EmptyTarget.Verify(both,2,3,move),"file appeared " + name);
                File.Move(path,Path.Combine(backup,name));
            }
            var temp = Directory.CreateDirectory(Path.Combine(root,"other","game")).FullName;
            var fresh = new Shelf { Where = new Location {GameRoot = Path.GetDirectoryName(temp),Path = Path.Combine(temp,"saves")} };
            var single = Library.Compare(a,fresh).Single(s => s.Id == "1-1");
            var emptyPlan = SlotEditor.Plan(single,a,fresh,SlotAction.Copy,true,false,true,2,3);
            EmptyTarget.Verify(new[] {a,fresh},2,3,emptyPlan);
            Check(!Directory.Exists(fresh.Path),"must not create empty folder");
            File.WriteAllText(fresh.Path,"fixture");
            Reject(() => EmptyTarget.Verify(new[] {a,fresh},2,3,emptyPlan),"folder replaced by file");

            var mirror = Directory.CreateDirectory(Path.Combine(a.Path,"sync")).FullName;
            File.Copy(original.A.Path,Path.Combine(mirror,"2-3-LT11.save"));
            Reject(() => EmptyTarget.Verify(both,2,3,copy),"mirror appeared after scan");
            a.Mirror = new Shelf { Where = new Location { Path = mirror }, IsSync = true };
            var all = new[] { a,b,a.Mirror };
            Reject(() => EmptyTarget.Verify(all,2,3,copy),"mirror file appeared after scan");
            a.Mirror.Files.Add("2-3-LT11.save",original.A);
            Check(EmptyTarget.Occupied(all,2,3),"mirror occupancy");
            Check(!EmptyTarget.Occupied(all,2,30),"similar number");
            a.Mirror.Problem = "unavailable";
            Check(EmptyTarget.Occupied(all,2,30),"incomplete read");
            Console.WriteLine("Drag guard checked page, position, both shelves, new sync copies, stale targets and move scope.");
        }
    }
}
