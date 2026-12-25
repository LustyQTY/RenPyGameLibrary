using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace SaveManager
{
    static class EngineTests
    {
        public static void Run(string tempRoot)
        {
            string root = Path.Combine(tempRoot, "游戏 测试");
            string install = Path.Combine(root, "EngineProbe");
            string app = Path.Combine(root, @"AppData\Roaming\RenPy");
            var engine = new SyncEngine(Path.Combine(tempRoot,@"Data\Backups"));
            Game Read()
            {
                var locations = Discovery.Find(app,new[]{install},false,CancellationToken.None,null);
                var game = Library.Read(locations,app,CancellationToken.None,null).Single();
                if (game.Shelves.Count != 2 || game.First.Mirror == null || game.Second.Where.GameRoot != install)
                    throw new Exception("Expected two locations and an engine mirror");
                return game;
            }

            var launch = GameLaunch.Best(GameLaunch.Choices(Read().Shelves),null);
            if (launch == null || launch.Exe != Path.Combine(install,"EngineProbe.exe"))
                throw new Exception("Did not discover the isolated launcher");
            var json = new JavaScriptSerializer();
            void Run(string phase)
            {
                var result = Path.Combine(root,"result-" + phase + ".json");
                if (File.Exists(result)) throw new IOException("A fresh test directory is required");
                File.WriteAllText(Path.Combine(root,"phase.txt"),phase);
                using var proc = launch.Start(true);
                if (!proc.WaitForExit(25000) || proc.ExitCode != 0 || !File.Exists(result))
                    throw new Exception("Engine failed at " + phase + ". Check " + result);
                var data = json.Deserialize<Dictionary<string,object>>(File.ReadAllText(result));
                if (!true.Equals(data["passed"])) throw new Exception("Round trip failed: " + phase);
                Console.WriteLine(phase + "   loaded " + data["loaded_slot"] + "   " +
                    json.Serialize(data["variables"]) + "   can_load " + json.Serialize(data["can_load"]));
            }
            BackupInfo Edit(string id,SlotAction action,int page=0,int position=0)
            {
                var game = Read();
                var a = game.First; var b = game.Second;
                var slot = Library.Compare(a,b).Single(s => s.Id == id);
                var changes = SlotEditor.Plan(slot,a,b,action,true,true,true,page,position,
                    mirrors:SlotEditor.Mirrors(a,b));
                if (changes.Files.Count != (action == SlotAction.Move ? 6 : 3))
                    throw new Exception("Expected all three physical copies");
                GameActivity.Check(GameActivity.AffectedRoots(game.Shelves,new[]{a.Path,b.Path}));
                return engine.EditSlots(changes.Files,"Probe " + action);
            }
            var remove = Edit("1-2",SlotAction.Delete);
            Run("deleted");
            var application = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
            var ui = new Manager(tempRoot,app,install);
            ui.StartDragTests(tempRoot);
            var refill = ui.DragAndConfirm("1-1",1,2,SlotAction.Copy,tempRoot);
            Run("refill");
            var move = ui.DragAndConfirm("1-2",2,3,SlotAction.Move,tempRoot);
            Run("check");
            foreach (var item in new[] {move,refill,remove}) engine.Undo(item.Id);
            Run("restore");
            ui.TestOccupied(tempRoot,null);
            var exchange = ui.TestOccupied(tempRoot,true);
            Run("swapleft");
            Run("swapright");
            engine.Undo(exchange.Id);
            var overwrite = ui.TestOccupied(tempRoot,false);
            Run("overwrite");
            engine.Undo(overwrite.Id);
            Run("recovered");
            ui.Window.Close();

            // Use actual engine saves and reload both archive entries from disk,
            // as when a player reopens the library in a later session.
            Run("archiveseed");
            var sourceGame=Read();
            var archiveRoot=Path.Combine(tempRoot,@"Data\Snapshots");
            var store=new SnapshotStore(archiveRoot);
            var quick=Library.Compare(sourceGame.First,sourceGame.Second).Single(s=>s.Id=="quick-1");
            var routeSource=Library.Compare(sourceGame.First,sourceGame.Second).Single(s=>s.Id=="1-1");
            var favorite=store.Create(sourceGame.Name,"快速进度",sourceGame.First,null,quick.A);
            var generated=store.Create(sourceGame.Name,"模拟路线档",sourceGame.Second,null,routeSource.B,generated:true);
            var destination=SlotEditor.Name(quick.Name,2,3);
            var originals=sourceGame.First.Files.ToDictionary(f=>f.Key,f=>f.Value.Hash);
            if(originals.Count!=3 || originals.ContainsKey(destination) || quick.A.Hash==routeSource.B.Hash)
                throw new Exception("Unexpected archive seed");
            void CheckCopies(string targetHash)
            {
                var game=Read();
                foreach(var shelf in new[]{game.First,game.First.Mirror,game.Second})
                {
                    if(shelf.Files.Count!=originals.Count+(targetHash==null ? 0 : 1) ||
                        originals.Any(f=>!shelf.Files.TryGetValue(f.Key,out var file) || file.Hash!=f.Value) ||
                        targetHash!=null && (!shelf.Files.TryGetValue(destination,out var entry) || entry.Hash!=targetHash))
                        throw new Exception("Unexpected archive write or undo at "+shelf.Path);
                }
            }
            BackupInfo InstallSaved(Snapshot original,bool replaced)
            {
                var reopened=new SnapshotStore(archiveRoot);
                var saved=reopened.List().Single(s=>s.Id==original.Id);
                var game=Read();
                var selected=GameLaunch.Best(GameLaunch.Choices(game.Shelves),null);
                var route=RouteInstall.FromArchive(selected,reopened,saved,app,game.Shelves);
                var plan=route.Plan(2,3);
                if(plan.Destination!=destination || plan.Files.Count!=3 || plan.Deleted!=0 ||
                    (replaced ? plan.Replaced : plan.Added)!=3)
                    throw new Exception("Archive write plan mismatch");
                var roots=GameActivity.AffectedRoots(game.Shelves,route.Targets.Select(t=>t.Path));
                return route.Commit(engine,2,3,"Archive test "+saved.Label,roots);
            }
            CheckCopies(null);
            var add=InstallSaved(favorite,false);
            CheckCopies(quick.A.Hash);
            Run("archivequick");
            var replace=InstallSaved(generated,true);
            CheckCopies(routeSource.B.Hash);
            Run("archiveroute");
            engine.Undo(replace.Id);
            CheckCopies(quick.A.Hash);
            Run("archiveback");
            engine.Undo(add.Id);
            Run("archiveoriginal");
            CheckCopies(null);
            var completed=new SnapshotStore(archiveRoot);
            var records=completed.List();
            foreach(var original in new[]{favorite,generated})
            {
                var record=records.Single(s=>s.Id==original.Id);
                var expected=record.Id==favorite.Id ? quick.A.Hash : routeSource.B.Hash;
                if(completed.Open(record,record.Parts.Single()).Files.Single().Value.Hash!=expected)
                    throw new Exception("Archive source changed");
            }
            Console.WriteLine("Reopened quick favourite and simulated route, native 2-3 load, overwrite, undo and original hashes passed.");
            application.Shutdown();
        }
    }
}
