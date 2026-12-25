using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SaveManager
{
    static class InstallTests
    {
        static void Require(bool ok,string operation)
        {
            if (!ok) throw new Exception(operation);
        }

        static void Reject(Action operation,string label)
        {
            try { operation(); }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException) { return; }
            throw new Exception("Accepted " + label);
        }

        static void Save(string path,string content)
        {
            using var z = ZipFile.Open(path,ZipArchiveMode.Create);
            using var stream = z.CreateEntry("log").Open();
            byte[] data = Encoding.UTF8.GetBytes(content);
            stream.Write(data,0,data.Length);
        }

        public static void Run(string root)
        {
            using (var workspace = new RouteWorkspace(root,_=>{}))
            {
                string stale = Path.Combine(RouteWorkspace.Parent,Guid.NewGuid().ToString("N"));
                string unrelated = Path.Combine(RouteWorkspace.Parent,"other-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.Combine(stale,"Game"));
                Directory.CreateDirectory(unrelated);
                File.WriteAllText(Path.Combine(stale,".route-library-v19"),Path.GetFileName(stale));
                RouteWorkspace.Recover();
                if (Directory.Exists(stale) || !Directory.Exists(workspace.Root) || !Directory.Exists(unrelated))
                    throw new Exception("recovery must remove only marked, inactive copies");
                Directory.Delete(unrelated);
            }
            string Dir(params string[] parts) => Directory.CreateDirectory(Path.Combine(root,Path.Combine(parts))).FullName;
            const string id = "Demo-123456789", sourceName = "1-1-LT1.save", target = "2-3-LT1.save";
            string home = Dir("Demo"), app = Dir("Roaming","RenPy"), origin = Dir("fresh");
            string local = Dir("Demo","game","saves"), system = Dir(app,id), mirror = Dir(system,"sync");
            string exe = Path.Combine(home,"Demo.exe");
            File.WriteAllText(exe,"Not executable");
            string options = Path.Combine(home,"game","options.rpy");
            string config = "define config.save_directory = \"" + id + "\"\ndefine config.version = \"1.2\"";
            File.WriteAllText(options,config);
            File.WriteAllText(Path.Combine(home,"game","gui.rpy"),"define gui.file_slot_cols = 3\ndefine gui.file_slot_rows = 2\n");
            var launch = new GameLaunch { Exe=exe,Shelf=new Shelf { Key=id,Where=new Location { GameRoot=home, Path=local, SaveId=id, Version="1.2" }}};
            string generated = Path.Combine(origin,sourceName);
            Save(generated,"route");
            var entry = SaveReader.Read(generated);
            var store = new SnapshotStore(Path.Combine(root,"Data","Snapshots"));
            var generatedShelf = new Shelf { Where=new Location { GameTitle="Demo",Path=origin,SaveId=id }};
            generatedShelf.Files.Add(sourceName,entry);
            var snap = store.Create("Demo","验证路线",generatedShelf,null,entry,true);
            var source = store.Open(snap,snap.Parts.Single());
            var engine = new SyncEngine(Path.Combine(root,"Data","Backups"));
            var old1 = Path.Combine(system,target);
            var old2 = Path.Combine(mirror,target);
            var fresh = Path.Combine(local,target);
            Save(old1,"one");
            Save(old2,"two");
            var hash1 = SaveReader.Read(old1).Hash;
            var hash2 = SaveReader.Read(old2).Hash;
            RouteInstall New() => new RouteInstall(launch,source,app);
            var route = New();
            var plan = route.Plan(2,3);
            Require(plan.Added == 1 && plan.Replaced == 2 && plan.Deleted == 0,"plan");
            Reject(() => route.Plan(2,7),"unknown cell");
            Reject(() => route.Plan(0,1),"bad page");
            launch.Shelf.Where.SaveId = "different";
            Reject(() => New(),"different game");
            launch.Shelf.Where.SaveId = id;
            BackupInfo Put(RouteInstall r,int page=2,int cell=3) => r.Commit(engine,page,cell,"test",Array.Empty<string>());
            File.WriteAllText(options,config.Replace("1.2","1.3"));
            Reject(() => Put(route),"changed installation");
            File.WriteAllText(options,config);
            var batch = Put(route);
            Require(new[]{fresh,old1,old2}.All(x => SaveReader.Read(x).Hash == entry.Hash),"copy+overwrite");
            Require(New().Plan(2,3).Files.Count == 0,"same content skipped");
            engine.Undo(batch.Id);
            Require(!File.Exists(fresh) && SaveReader.Read(old1).Hash == hash1 && SaveReader.Read(old2).Hash == hash2,"undo");
            var same = Put(route,1,1);
            Require(New().FirstEmpty() == (1,2),"find first free cell");
            Require(new[]{system,local,mirror}.All(path => SaveReader.Read(Path.Combine(path,sourceName)).Hash == entry.Hash),"identical names");
            engine.Undo(same.Id);
            var alias = Path.Combine(local,"02-3-LT8.save");
            Save(alias,"conflict");
            Reject(() => Put(route),"new alias");
            File.Move(alias,Path.Combine(root,"alias.save"));
            string displaced = Path.Combine(root,"displaced.save");
            File.Move(old2,displaced);
            Reject(() => Put(route),"removed copy");
            Save(old2,"updated");
            Reject(() => Put(route),"updated copy");
            Require(!File.Exists(fresh) && SaveReader.Read(old1).Hash == hash1,"no partial writes");
            CheckArchiveWrites(root,launch,app,system,store,snap,engine,options,config);
            Dir(local,"sync");
            Reject(() => Put(route),"new mirror");
            launch.Shelf.Where.SaveId = null;
            launch.Shelf.Key = local;
            File.WriteAllText(options,"define config.version = \"1.2\"");
            var live = New();
            Require(live.Targets.Length == 4,"dynamic ID");
            string portable = Dir(home,"Ren'Py Data",id);
            Reject(() => Put(live),"different save location");
            var portableRoute = New();
            Require(portableRoute.Targets.Any(s => s.Path == portable) && !portableRoute.Targets.Any(s => s.Path == system),"portable data");
            source.Where.SaveId = @"..\wrong";
            Reject(() => New(),"relative ID");
            source.Where.SaveId = id;
            Require(SaveReader.Read(source.Files.Single().Value.Path).Hash == entry.Hash,"snapshot preserved");
            Manager.VerifyInstallLayout(root,live);
            Require(SaveReader.Read(old1).Hash == hash1 && !File.Exists(fresh),"cancelled write");
            Console.WriteLine("Generated route slot, aliases, sync+AppData, portable, stale files, same-name edit and rollback passed.");
        }

        static void CheckArchiveWrites(string root,GameLaunch launch,string app,string system,SnapshotStore store,
            Snapshot generated,SyncEngine engine,string options,string config)
        {
            var local=launch.Shelf;
            var id=local.Where.SaveId;
            var data=new Shelf {Key=id,Where=new Location {Path=system,SaveId=id,IsAppData=true}};
            var library=new[]{local,data};
            var alternate=Directory.CreateDirectory(Path.Combine(root,"Next","game","saves")).FullName;
            var other=new GameLaunch {Shelf=new Shelf {Key=id,Where=new Location {GameRoot=Path.Combine(root,"Next"),
                Path=alternate,SaveId=id,Version="1.3"}}};
            File.WriteAllText(Path.Combine(root,"Next","game","options.rpy"),config.Replace("1.2","1.3"));
            RouteInstall Pick(Snapshot snap) => RouteInstall.FromArchive(launch,store,snap,app,library);
            BackupInfo Write(RouteInstall plan) => plan.Commit(engine,4,5,"archive",Array.Empty<string>());
            var places=new[]{local.Path,system,Path.Combine(system,"sync")};
            var name="4-5-LT1.save";
            var gamePath=Path.Combine(local.Path,name);
            var multi=library.Concat(new[]{other.Shelf}).ToArray();
            Require(RouteInstall.Choices(generated,app,multi).Count==2,"offer matching versions");
            var cross=RouteInstall.FromArchive(other,store,generated,app,multi);
            var batch=Write(cross);
            Require(File.Exists(Path.Combine(alternate,name)) && !File.Exists(gamePath),"only selected version");
            engine.Undo(batch.Id);
            other.Shelf.Where.SaveId="unrelated";
            Reject(()=>RouteInstall.FromArchive(other,store,generated,app,multi),"unrelated version with matching inferred key");
            Reject(()=>RouteInstall.FromArchive(launch,store,generated,app,new[]{data}),"unscanned install");
            foreach (var source in new[]{"1-3","auto-2","quick-1","quit_save"})
            {
                var file=source+"-LT1.save";
                var path=Path.Combine(system,file);
                Save(path,"favorite "+file);
                var entry=SaveReader.Read(path);
                data.Files.Add(file,entry);
                var favorite=store.Create("Demo",source,local,data,entry);
                var route=Pick(favorite);
                Require(route.FirstEmpty()==(1,1) && route.Plan(4,5).Added==3 && route.BackupLabel=="收藏存档","favorite plan");
                var added=Write(route);
                Require(places.All(p=>SaveReader.Read(Path.Combine(p,name)).Hash==entry.Hash) &&
                    Pick(favorite).Plan(4,5).Files.Count==0,"all locations, identical repeat");
                engine.Undo(added.Id);
                Require(places.All(p=>!File.Exists(Path.Combine(p,name))) && SaveReader.Read(path).Hash==entry.Hash &&
                    store.Open(favorite,favorite.Parts.Single()).Files.Single().Value.Hash==entry.Hash,"undo preserves favorite and source");
                var standalone=RouteInstall.FromArchive(null,store,favorite,app,new[]{data});
                Require(standalone.Targets.Length==2 && standalone.Plan(4,5).Added==2,"AppData-only and sync");
                var renamed=store.Rename(favorite,"new "+source);
                Reject(()=>Write(route),"renamed during review");
                var stale=Pick(renamed);
                var removed=store.SetRemoved(renamed,true);
                Reject(()=>Write(stale),"removed during review");
                Reject(()=>Pick(removed),"removed record");
                Require(places.All(p=>!File.Exists(Path.Combine(p,name))),"stale archive wrote a file");
            }
            var first=data.Files.First();
            var fileCopy=Path.Combine(local.Path,first.Key);
            File.Copy(first.Value.Path,fileCopy);
            local.Files.Add(first.Key,SaveReader.Read(fileCopy));
            var group=store.Create("Demo","group",local,null);
            Reject(()=>Pick(group),"whole snapshot with one file");
            var single=store.Create("Demo","local",local,null,local.Files.Values.Single());
            var gui=Path.Combine(launch.Root,"game","gui.rpy");
            var previous=File.ReadAllText(gui);
            var ready=Pick(single);
            File.WriteAllText(gui,previous.Replace("rows = 2","rows = 1"));
            Reject(()=>Write(ready),"layout changed");
            File.WriteAllText(gui,previous+"define config.linear_saves_page_size = 6\n");
            Reject(()=>Pick(single),"custom naming");
            File.WriteAllText(gui,previous);
            local.Where.SaveId=null;
            File.WriteAllText(options,"define config.version = \"1.2\"");
            var dynamic=Pick(single);
            Require(dynamic.Targets.Length==3,"match packed game by live file");
            File.Move(fileCopy,Path.Combine(root,"removed-proof.save"));
            Reject(()=>Write(dynamic),"stale packed game match");
            Reject(()=>Pick(single),"stale packed game scan");
            local.Files.Clear();
            var limited=Pick(single);
            Require(limited.Targets.Length==1 && limited.Targets[0].Path==local.Path,"do not use guessed key");
            File.WriteAllText(options,config);
            Reject(()=>Write(limited),"changed previously unknown game ID");
            local.Where.SaveId=id;
            Require(!File.Exists(gamePath),"changed metadata caused a write");
            Console.WriteLine("Archive versions, auto/quick/quit/manual, undo, stale sources, standalone, packed identity and layout passed.");
        }
    }

    partial class Manager
    {
        internal static void VerifyInstallLayout(string root,RouteInstall route)
        {
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var ui = new Manager(root,false);
            var win = ui.Window;
            void Hidden(Window w)
            {
                w.WindowStartupLocation = WindowStartupLocation.Manual;
                w.Left = -5900;
                w.Top = -3900;
                w.ShowActivated = false;
                w.ShowInTaskbar = false;
                w.Show();
            }
            Hidden(win);
            var p = ui.InstallWindow(route,"第 2 章 · 结尾");
            Hidden(p.Win);
            p.Win.UpdateLayout();
            var row = p.List.Children.OfType<StackPanel>().First();
            var fields = row.Children.OfType<TextBox>().ToArray();
            var write = p.Actions.Children.OfType<Button>().Last();
            fields[0].Text = "2";
            fields[1].Text = "7";
            if (write.IsEnabled) throw new Exception("invalid target enabled");
            var third = p.List.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ElementAt(2);
            third.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (!write.IsEnabled || fields[1].Text != "3" || (string)write.Content != "核对覆盖")
                throw new Exception("occupied cell");
            bool reviewed = false;
            p.Win.Dispatcher.BeginInvoke(new Action(() => {
                var dialog = p.Win.OwnedWindows.Cast<Window>().Single();
                reviewed = dialog.Title.Contains("确认覆盖");
                dialog.Close();
            }));
            write.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (!reviewed || ui.writing) throw new Exception("cancelled review");
            p.Win.UpdateLayout();
            var surface = new RenderTargetBitmap((int)p.Win.ActualWidth,(int)p.Win.ActualHeight,96,96,PixelFormats.Pbgra32);
            surface.Render(p.Win);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(surface));
            using var output = File.Create(Path.Combine(root,"install.png"));
            encoder.Save(output);
            p.Close();
            win.Close();
            app.Shutdown();
        }
    }
}
