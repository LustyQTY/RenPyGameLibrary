using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace SaveManager
{
    static class SwapEngineTests
    {
        static void Check(bool ok, string why)
        {
            if (!ok) throw new Exception(why);
        }

        static string Reject(Action action, string why)
        {
            try { action(); }
            catch (IOException e) { return e.Message; }
            throw new Exception("Expected rejection: " + why);
        }

        static string Hash(string path)
        {
            if (!File.Exists(path)) return null;
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "");
        }

        static CopyItem Item(string from, string to) =>
            new CopyItem { From = from, To = to, SourceHash = Hash(from), TargetHash = Hash(to) };

        public static void Run(string tempRoot)
        {
            try { Verify(tempRoot); }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                Console.Error.WriteLine(ex.StackTrace);
                Environment.Exit(1);
            }
        }

        static void Verify(string tempRoot)
        {
            var app = Directory.CreateDirectory(Path.Combine(tempRoot, "AppData", "测试游戏")).FullName;
            var game = Directory.CreateDirectory(Path.Combine(tempRoot, "game", "saves")).FullName;
            var sync = Directory.CreateDirectory(Path.Combine(app, "sync")).FullName;
            var backup = Path.Combine(tempRoot, "Data", "Backups");
            var engine = new SyncEngine(backup);
            string Left(string folder) => Path.Combine(folder, "1-1-LT12.save");
            string Right(string folder) => Path.Combine(folder, "2-3-LT12.save");
            string x = Left(app), y = Right(sync);
            File.WriteAllText(x, "第一份进度");
            File.WriteAllText(y, "第二份进度");
            var stamp = new DateTime(2023, 9, 20, 14, 5, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(x, stamp);
            File.SetLastWriteTimeUtc(y, stamp.AddHours(1));
            File.Copy(x, Left(game));
            File.Copy(y, Right(app));
            string hx = Hash(x), hy = Hash(y);
            var folders = new[] { app, game, sync };
            var swap = folders.SelectMany(folder => new[] { Item(y, Left(folder)), Item(x, Right(folder)) }).ToArray();
            void Original()
            {
                Check(swap.All(i => Hash(i.To) == i.TargetHash) && File.GetLastWriteTimeUtc(x) == stamp &&
                    File.GetLastWriteTimeUtc(y) == stamp.AddHours(1), "restore old values, missing files and dates");
            }
            void Invalid(params CopyItem[] items)
            {
                Reject(() => engine.SwapSlots(items, ""), "invalid swap");
                Original();
            }
            CopyItem[] Pair(string first, string second) => new[] { Item(first,second), Item(second,first) };
            string Save(string name, string value)
            {
                string path = Path.Combine(game,name + ".save");
                File.WriteAllText(path,value);
                return path;
            }
            string quick = Save("quick-2-LT12","Q");
            string auto = Save("auto-9-LT12","A");
            string quit = Save("quit_save-LT12","E");
            Invalid();
            Invalid(swap[0]);
            Invalid(swap.Concat(new[]{swap[0]}).ToArray());
            Invalid(swap.Take(4).ToArray()); // second source does not participate as a target
            Invalid(swap.Where((i,n) => n != 3).ToArray()); // missing half in one folder
            Invalid(Item(x,x),Item(y,y));
            Invalid(Item(x,quick),Item(quick,y),Item(y,x));
            Invalid(Item(x,y),new CopyItem { To = x, TargetHash = hx });
            Invalid(Pair(x,Left(game)));
            Invalid(Pair(quick,Save("1-7-LT12","Q")));
            foreach (string name in new[]{"auto-1-LT1","auto-0-LT12","quick-01-LT12","1-0-LT12",
                "1-02-LT12","0-2-LT12","自定义-LT12","quit_save","2-3-LT012"})
                Invalid(Pair(quick,Save(name,"bad")));
            var conflict = Save("2-3-LT12","independent third version");
            Reject(() => engine.SwapSlots(folders.SelectMany(folder => new[] {
                Item(y,Left(folder)),Item(x,Right(folder))}),""),"conflicting mirror");
            Reject(() => engine.SwapSlots(swap,""),"stale absent destination");
            Check(File.ReadAllText(conflict) == "independent third version","preserve conflicting version");
            File.Move(conflict,conflict + ".retained");
            Original();
            Reject(() => engine.Apply(swap,""),"unchanged ordinary sync");
            Reject(() => engine.EditSlots(swap,""),"unchanged edit cycle guard");
            Reject(() => engine.EditSlots(new[]{Item(x,auto)},""),"old edit may not target auto");
            Reject(() => engine.OverwriteSlots(swap,""),"overwrite cycle");
            Reject(() => engine.OverwriteSlots(new[]{ Item(x,Right(game)) },""),"no occupied target");
            Reject(() => engine.OverwriteSlots(new[]{Item(x,auto),Item(x,quick)},""),"two targets");
            Reject(() => engine.OverwriteSlots(new[]{Item(x,y), Item(Left(game),Right(app))},""),"two sources");
            Reject(() => engine.OverwriteSlots(new[]{Item(x,x)},""),"same name");
            Reject(() => engine.OverwriteSlots(new[]{new CopyItem { To = y,TargetHash = hy }},""),"delete");
            Reject(() => new SyncEngine(backup,_ => 0).SwapSlots(swap,""),"backup space");
            Check(!engine.History().Any(),"invalid plan created a record");
            Original();

            // Hold the second destination open. The first write must be undone automatically.
            using (File.Open(Right(app),FileMode.Open,FileAccess.Read,FileShare.Read))
                Check(Reject(() => engine.SwapSlots(swap,"locked"),"locked second slot").Contains("已恢复"),"automatic rollback");
            Original();
            Check(!engine.History().Any(),"rolled-back swap left an active batch");
            var record = engine.SwapSlots(swap,"交换");
            Check(record.Count == 6 && record.Targets.Length == 3 && engine.History().Single().Problem == null,"one batch");
            Check(folders.All(d => Hash(Left(d)) == hy && Hash(Right(d)) == hx &&
                File.GetLastWriteTimeUtc(Left(d)) == stamp.AddHours(1) && File.GetLastWriteTimeUtc(Right(d)) == stamp),
                "both directions from original staged versions");
            var dir = Path.Combine(backup,record.Id);
            Check(Directory.GetFiles(dir,"*.before.bak").Length == 4 && Directory.GetFiles(dir,"*.after.bak").Length == 6,
                "both versions archived");
            var archived = Path.Combine(dir,"0001.before.bak");
            var bytes = File.ReadAllBytes(archived);
            File.WriteAllText(archived,"damaged");
            Reject(() => engine.Undo(record.Id),"damaged backup");
            Check(swap.All(i => Hash(i.To) == i.SourceHash),"damaged archive wrote files");
            File.WriteAllBytes(archived,bytes);
            File.SetLastWriteTimeUtc(archived,stamp);
            File.WriteAllText(x,"later progress");
            Reject(() => engine.Undo(record.Id),"newer user progress");
            Check(File.ReadAllText(x) == "later progress" && Hash(y) == hx,"new progress preserved");
            File.Copy(Left(game),x,true);
            using (File.Open(Left(game),FileMode.Open,FileAccess.Read,FileShare.Read))
                Reject(() => engine.Undo(record.Id),"interrupt undo");
            engine = new SyncEngine(backup);
            Check(engine.History().Single().Title.Contains("未完成"),"discover pending journal");
            engine.Undo(record.Id);
            Original();

            foreach (string other in new[] {auto,quick,quit})
            {
                string old = Hash(other);
                var op = engine.SwapSlots(Pair(Left(game),other),"special slot");
                Check(Hash(Left(game)) == old && Hash(other) == hx,"automatic, quick and quit slots");
                engine.Undo(op.Id);
                Original();
            }
            var special = engine.SwapSlots(Pair(auto,quick),"two special slots");
            Check(File.ReadAllText(auto) == "Q" && File.ReadAllText(quick) == "A","non-manual pair");
            engine.Undo(special.Id);
            var added = Path.Combine(app,Path.GetFileName(auto));
            var overwrite = new[] { Item(quick,added), Item(quick,auto) };
            using (File.Open(auto,FileMode.Open,FileAccess.Read,FileShare.Read))
                Reject(() => engine.OverwriteSlots(overwrite,""),"occupied overwrite locked");
            Check(!File.Exists(added) && File.ReadAllText(auto) == "A","rollback new copy");
            var replacement = engine.OverwriteSlots(overwrite,"覆盖");
            Check(File.ReadAllText(quick) == "Q" && Hash(auto) == Hash(quick) && Hash(added) == Hash(auto),
                "overwrite retains source");
            new SyncEngine(backup).Undo(replacement.Id);
            Check(!File.Exists(added) && File.ReadAllText(auto) == "A" && !engine.History().Any(),"undo overwrite");
            Console.WriteLine("Swap and overwrite: mixed roots, missing copies, timestamps, conflicts, invalid plans, rollback, restart and undo passed.");
        }
    }
}
