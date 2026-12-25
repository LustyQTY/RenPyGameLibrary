using System;
using System.IO;
using System.Linq;

namespace SaveManager
{
    static class PairGuardTests
    {
        static void Reject(Action action,string reason)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException) { return; }
            throw new Exception("PairGuard accepted " + reason);
        }

        public static void Run(string root)
        {
            var game = Fixtures.Create(root).First();
            var a = game.First;
            var b = game.Second;
            var both = new[] {a,b};
            const string from = "1-3-LT1.save", to = "1-2-LT1.save";
            void Check() => PairGuard.Verify(both,from,to);
            Check(); // From only exists in A, to only in B.
            PairGuard.Verify(new[] {a,null},"QUICK-1-LT1.SAVE","auto-1-LT1.save");
            Reject(() => PairGuard.Verify(both,from,"1-3-LT2.save"),"same slot");
            Reject(() => PairGuard.Verify(both,from,"..\\1-2-LT1.save"),"custom path");
            string moved = Path.Combine(root,"moved.save");
            File.Move(a.Files[from].Path,moved);
            Reject(Check,"missing source");
            File.Move(moved,a.Files[from].Path);
            File.Move(b.Files[to].Path,moved);
            Reject(Check,"missing target");
            File.Move(moved,b.Files[to].Path);

            string extra = Directory.CreateDirectory(Path.Combine(root,"extra")).FullName;
            foreach (var name in new[] { to,"1-3-LT5.save","001-03-lt1.SAVE","01-2.SAVE" })
            {
                var file = Path.Combine(a.Path,name);
                File.Copy(a.Files[from].Path,file);
                Reject(Check,"alias " + name);
                File.Move(file,Path.Combine(extra,name));
            }
            foreach (var pair in new[] { ("auto-1","AUTO-001-LT2.save"),("quick-1","quick-01.save"),("quit_save","quit_save-LT99.save") })
            {
                string file = Path.Combine(b.Path,pair.Item2);
                File.Copy(b.Files[to].Path,file);
                Reject(() => PairGuard.Verify(both,pair.Item1 + "-LT1.save",to),pair.Item2);
                File.Move(file,Path.Combine(extra,pair.Item2));
            }
            var fresh = new Shelf { Where = new Location { Path = Path.Combine(root,"not-created"), IsAppData = true } };
            PairGuard.Verify(new[] {a,b,fresh},from,to);
            if (Directory.Exists(fresh.Path)) throw new Exception("Guard created a folder");
            fresh.Where.IsAppData = false;
            Reject(() => PairGuard.Verify(new[] {fresh},from,to),"missing loose location");
            fresh.Where.Path = @"\\invalid\folder";
            Reject(() => PairGuard.Verify(new[] {fresh},from,to),"network path");
            var sync = Directory.CreateDirectory(Path.Combine(a.Path,"sync")).FullName;
            File.Copy(a.Files[from].Path,Path.Combine(sync,"1-30-LT99.save"));
            File.Copy(a.Files[from].Path,Path.Combine(sync,"custom.save"));
            Check(); // Other saves don't block this pair.
            File.Copy(a.Files[from].Path,Path.Combine(sync,"1-03-LT8.save"));
            Reject(Check,"new sync copy");
            a.Mirror = new Shelf { Where = new Location { Path = sync }, IsSync = true };
            Check(); // Explicitly excluded existing mirror.
            Reject(() => PairGuard.Verify(new[] {a,b,a.Mirror},from,to),"included sync alias");
            a.Problem = "incomplete";
            Reject(Check,"partial scan");
            Console.WriteLine("Occupied slot presence, aliases, separate locations, empty leaves and sync scope passed.");
        }
    }
}
