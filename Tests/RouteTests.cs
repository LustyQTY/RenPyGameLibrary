using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace SaveManager
{
    static class RouteTests
    {
        static void Assert(bool ok,string what)
        {
            if (!ok) throw new InvalidDataException(what);
        }
        public static void Run(string root)
        {
            try { Test(root); }
            catch (Exception ex) { Console.WriteLine(ex.Message);throw; }
        }
        static void Test(string root)
        {
            string source = Environment.GetEnvironmentVariable("ROUTE_GAME");
            var archive = new SnapshotStore(Path.Combine(root,"Snapshots"));
            var a = new Shelf();
            var b = new Shelf();
            for (int i = 1; i <= 6; i++) (i%2 == 0 ? a : b).Files.Add("1-"+i+"-LT"+i+".save",null);
            a.Files.Add("auto-1-LT1.save",null);
            Assert(RouteEngine.FreeSlot(new[] {a,b}) == "2-1","slot reservation across mirrors");
            Assert(RouteEngine.Check(null) != null,"no game");
            foreach (var invalid in new[] {
                new RouteChoices(), new RouteChoices { Ending = "unknown" },
                new RouteChoices { Ending="negotiate", PriorFight=true },
                new RouteChoices { Ending="fight", Player="[bad]" }
            })
            {
                bool refused = false;
                try { StrayProfile.Plan(root,invalid,"1-1",out _,out _); }
                catch (ArgumentException) { refused = true; }
                Assert(refused,"invalid input");
            }
            if (string.IsNullOrWhiteSpace(source))
            {
                Console.WriteLine("Set ROUTE_GAME to the trusted Stray Incubus Season 2 folder for the native integration test.");
                return;
            }
            var app = Directory.CreateDirectory(Path.Combine(root,"AppData")).FullName;
            var items = Discovery.Find(app,new[] {source},false,CancellationToken.None,_=>{});
            var games = Library.Read(items,app,CancellationToken.None,_=>{});
            var game = games.Single(x => x.Key == StrayProfile.Id);
            var launch = GameLaunch.Best(GameLaunch.Choices(game.Shelves),null);
            Assert(launch != null,"missing launcher");
            Console.WriteLine("Detected "+launch.Exe+" "+launch.Shelf.Where.Version);
            var reason = RouteEngine.Check(launch);
            Assert(reason == null,reason);
            string version = launch.Shelf.Where.Version;
            launch.Shelf.Where.Version = "Chapter_3";
            Assert(RouteEngine.Check(launch) != null,"version lock");
            launch.Shelf.Where.Version = version;

            using var cancel = new CancellationTokenSource();
            try
            {
                RouteEngine.Generate(launch,new RouteChoices {Ending="leave"},archive,"1-1",
                    text => { if (text.Contains("%")) cancel.Cancel(); },cancel.Token);
                throw new Exception("cancelled generation did not stop");
            }
            catch (OperationCanceledException) { Assert(!archive.List().Any(),"partial snapshot"); }
            var paths = new[] {
                new RouteChoices { Ending="negotiate" },
                new RouteChoices { Ending="leave" },
                new RouteChoices { Ending="fight" },
                new RouteChoices { Ending="fight", PriorFight=true, Player="流星", Focus=true, Spare=false, Bold=true }
            };
            int iSlot = 0;
            foreach (var route in paths)
            {
                string slot = "1-"+(++iSlot);
                Assert(RouteEngine.FreeSlot(Array.Empty<Shelf>(),archive.List()) == slot,"reserved generated slot");
                Console.WriteLine("Starting "+slot+" "+route.Ending);
                var item = RouteEngine.Generate(launch,route,archive,slot,
                    text => { if (!text.Contains("%")) Console.WriteLine(text); },CancellationToken.None);
                var record = archive.List().Single(s => s.Id == item.Id);
                var part = record.Parts.Single();
                Assert(part.Generated && record.Favorite && part.SaveId == game.Key,"snapshot identity");
                var saved = archive.Open(record,part).Files.Single();
                Assert(saved.Key == slot+"-LT1.save" && saved.Value.HasPreview && saved.Value.GameVersion == version,"slot and version");
                Console.WriteLine("Verified "+saved.Key+" "+record.Label+" "+saved.Value.Hash);
            }
            Assert(!Directory.EnumerateDirectories(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data","Temp")).Any(),"temporary copy left behind");
            Assert(archive.List().Count == paths.Length,"separate snapshots");
            Manager.VerifyRouteFlow(root,launch,game);
        }
    }

    partial class Manager
    {
        internal static void VerifyRouteFlow(string root,GameLaunch install,Game selected)
        {
            var app = new System.Windows.Application { ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown };
            var ui = new Manager(Path.Combine(root,"ui"),false);
            var main = ui.Window;
            main.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
            main.Left = -6400;
            main.Top = -4500;
            main.ShowInTaskbar = main.ShowActivated = false;
            main.Show();
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            void Pump(Func<bool> completed)
            {
                var end = DateTime.UtcNow.AddSeconds(100);
                while (!completed())
                {
                    if (DateTime.UtcNow > end) throw new Exception("route UI timeout");
                    var frame = new System.Windows.Threading.DispatcherFrame();
                    main.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                    Thread.Sleep(15);
                }
            }
            try
            {
                ui.game = selected;
                ui.games.Add(selected);
                ui.games.Add(new Game { Shelves = new System.Collections.Generic.List<Shelf> {
                    new Shelf {Key="wrong",Where=new Location { Path=Path.Combine(root,"wrong") }}
                }});
                void Click(Popup p,string name)
                {
                    var button = (System.Windows.Controls.Button)p.Win.FindName(name);
                    if (!button.IsEnabled) throw new Exception(name+" disabled");
                    button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                }
                Popup Start()
                {
                    var p = ui.RouteWindow(install,"2-1");
                    p.Win.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
                    p.Win.Left = main.Left;
                    p.Win.Top = main.Top;
                    p.Win.ShowActivated = false;
                    p.Win.Show();
                    ((System.Windows.Controls.RadioButton)p.Win.FindName("RoutePriorFight")).IsChecked = true;
                    ((System.Windows.Controls.RadioButton)p.Win.FindName("RouteLeave")).IsChecked = true;
                    Click(p,"RouteStart");
                    return p;
                }
                string Status(Popup p) => ((System.Windows.Controls.TextBlock)p.Win.FindName("RouteStatus")).Text;
                var cancel = Start();
                Pump(() => !ui.writing || Status(cancel).Contains("自动游玩") || Status(cancel).Contains("33 次"));
                if (!ui.writing) throw new Exception("unexpected end "+Status(cancel));
                Click(cancel,"RouteCancel");
                Pump(() => !ui.writing);
                if (ui.snapshots.List().Any() || !Status(cancel).Contains("取消")) throw new Exception("cancel failed");
                cancel.Close();
                var p = Start();
                Pump(() => !ui.writing);
                if (p.Win.FindName("RouteReview") == null) throw new Exception("no successful preview "+Status(p));
                var saved = ui.snapshots.List().Single();
                var part = saved.Parts.Single();
                var copy = ui.snapshots.Open(saved,part);
                var preview = ui.ContentsWindow(saved,part,copy,p);
                var target = preview.Header.Children.OfType<System.Windows.Controls.ComboBox>().Single();
                if (target.SelectedIndex != 0 || target.Items.Count <= 1 ||
                    target.Items.Cast<System.Windows.Controls.ComboBoxItem>().Skip(1).Any(x => ((Shelf)x.Tag).Key != StrayProfile.Id))
                    throw new Exception("restore targets");
                preview.Close();
                p.Close();
                Console.WriteLine("WPF in-flight cancellation, retry, native reload, preview and restore filtering passed.");
            }
            finally { main.Close(); app.Shutdown(); }
        }
    }
}
