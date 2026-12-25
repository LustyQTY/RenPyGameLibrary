using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SaveManager
{
    partial class Manager
    {
        void CheckArchiveManagement(Slot conflict,Action<Window> hide,Action<Button> click,Action<Func<bool>> pump,
            Action endFrame,Action<FrameworkElement,string> snap)
        {
            T Find<T>(DependencyObject root,string name) where T : FrameworkElement =>
                LogicalTreeHelper.FindLogicalNode(root,name) as T ?? throw new Exception("Missing "+name);
            void Modal(Window owner,Button trigger,Action<Window> confirm)
            {
                Window.Dispatcher.BeginInvoke(new Action(()=>{
                    var w=owner.OwnedWindows.Cast<Window>().Single(x=>x.IsVisible);
                    w.UpdateLayout();
                    confirm(w);
                }),DispatcherPriority.ApplicationIdle);
                click(trigger);
            }
            var favorite=snapshots.List().Single(i=>i.Label=="初次登上观景台");
            var poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(90)};
            bool opened=false;
            poll.Tick+=(_,__)=>{
                var win=Window.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible && w.Title.StartsWith("收藏与快照"));
                if(win==null)return;
                poll.Stop();
                opened=true;
                win.Close();
            };
            poll.Start();
            click(Btn("Archive"));
            pump(()=>opened && Btn("Archive").IsEnabled);
            var detail=DetailWindow(conflict);
            hide(detail.Win);
            var left=Find<Button>(detail.Win,"FavoriteA");
            var right=Find<Button>(detail.Win,"FavoriteB");
            pump(()=>left.IsEnabled && right.IsEnabled);
            Require(left.Tag==null && (right.Tag as Snapshot)?.Id==favorite.Id,"Conflicting slot must not share favourite");
            snap(detail.Win,"favorite-active");
            Modal(detail.Win,right,w=>w.Close());
            Require(snapshots.List().Count==3,"Cancelled removal");
            Modal(detail.Win,right,w=>click(Find<Button>(w,"ArchiveConfirm")));
            pump(()=>detail.Win.IsEnabled && right.IsEnabled && right.Tag==null);
            Require(snapshots.List().Count==2 && snapshots.List(true).Single().Id==favorite.Id,"Detail unstar");
            click(Find<Button>(detail.Win,"FavoriteUndo"));
            pump(()=>detail.Win.IsEnabled && right.IsEnabled && right.Tag!=null);
            Require(snapshots.List(true).Count==0 && snapshots.List().Count==3,"Detail undo");
            Modal(detail.Win,right,w=>click(Find<Button>(w,"ArchiveConfirm")));
            pump(()=>detail.Win.IsEnabled && right.IsEnabled && right.Tag==null);
            detail.Close();
            var generated=snapshots.Create(game.Name,"路线末尾 · 第二章",a,null,conflict.A,true);
            var p=ArchiveWindow(snapshots.List());
            hide(p.Win);
            Button ButtonIn(string name)
            {
                var action=name=="Restore" || name=="Remove" || name=="Delete" || name=="Rename";
                DependencyObject scope=action ? p.List.Children.OfType<Border>().Single(c=>c.IsVisible) : p.Win;
                var button=Find<Button>(scope,"Archive"+name);
                if(action) Require(button.IsVisible && button.IsEnabled,"Action must be visible "+name);
                return button;
            }
            void Ready() {pump(()=>p.List.IsEnabled);p.Win.UpdateLayout();}
            void Choose(int i){click(ButtonIn("Tab"+i));Ready();}
            var field=Find<TextBox>(p.Win,"ArchiveSearch");
            var undo=ButtonIn("Undo");
            var removedButton=ButtonIn("Tab4");
            Choose(4);
            Require(removedButton.Content.ToString().Contains("1"),"Removed count");
            Require(LogicalTreeHelper.FindLogicalNode(p.List,"ArchiveWrite")==null,"Removed records cannot write slots");
            endFrame();
            snap(p.Win,"archive-removed");
            click(ButtonIn("Restore"));
            Ready();
            Require(snapshots.List(true).Count==0 && undo.IsVisible,"Restore and show undo");
            click(undo);
            Ready();
            Require(snapshots.List(true).Single().Id==favorite.Id,"Undo restore");
            click(ButtonIn("Restore"));
            Ready();
            Choose(0);
            field.Text="观景台";
            Modal(p.Win,ButtonIn("Rename"),w=>{
                var input=Find<TextBox>(w,"ArchiveLabel");
                var save=Find<Button>(w,"ArchiveSave");
                input.Text="   ";
                Require(!save.IsEnabled,"Rename empty");
                input.Text="山崖边 · 观景台";
                Require(save.IsEnabled,"Enable valid rename");
                click(save);
            });
            Ready();
            Require(snapshots.List().Single(x=>x.Id==favorite.Id).Label=="山崖边 · 观景台","Rename");
            click(undo);
            Ready();
            Require(snapshots.List().Any(x=>x.Label==favorite.Label),"Undo rename");
            click(ButtonIn("Clear"));
            Choose(2);
            Modal(p.Win,ButtonIn("Remove"),w=>click(Find<Button>(w,"ArchiveConfirm")));
            Ready();
            Require(snapshots.List(true).Single().Parts.Count==2,"Snapshot remove");
            click(undo);
            Ready();
            Require(snapshots.List(true).Count==0 && !undo.IsVisible,"Snapshot undo");
            Choose(0);
            Require(ButtonIn("Tab1").Content.ToString().EndsWith("2") && ButtonIn("Tab3").Content.ToString().EndsWith("1"),
                "Generated saves and manual favourites must not be counted twice");
            CheckArchiveWrites(hide,click,pump,endFrame,snap);
            endFrame();
            snap(p.Win,"archive-all");
            SetTheme("Dark");
            endFrame();
            snap(p.Win,"archive-dark");
            SetTheme("Light");
            p.Win.Width=p.Win.MinWidth;
            p.Win.Height=400;
            endFrame();
            var searchStart=field.TranslatePoint(new Point(),p.Win).X;
            Require(removedButton.TranslatePoint(new Point(removedButton.ActualWidth,0),p.Win).X<=searchStart+1,"Archive tabs overlap");
            snap(p.Win,"archive-narrow");
            Choose(3);
            Modal(p.Win,ButtonIn("Remove"),w=>click(Find<Button>(w,"ArchiveConfirm")));
            Ready();
            Choose(4);
            Modal(p.Win,ButtonIn("Delete"),w=>{snap(w,"archive-permanent");w.Close();});
            Require(snapshots.List(true).Single().Id==generated.Id,"Cancelled purge");
            Modal(p.Win,ButtonIn("Delete"),w=>click(Find<Button>(w,"ArchiveConfirm")));
            Ready();
            Require(snapshots.List(true).Count==0 && snapshots.List().Count==3 &&
                SaveReader.Read(conflict.A.Path).Hash==conflict.A.Hash && SaveReader.Read(conflict.B.Path).Hash==conflict.B.Hash,
                "Delete affected unrelated files");
            p.Close();
            Console.WriteLine("Archive starring, cancel, restoration, renaming, undo, narrow layout and purge passed.");
        }

        void CheckArchiveWrites(Action<Window> hide,Action<Button> click,Action<Func<bool>> pump,
            Action endFrame,Action<FrameworkElement,string> snap)
        {
            // The main UI tour uses display-only paths in Settings. Point this window at
            // the actual synthetic profile and game created by Fixtures.Create instead.
            var app=Path.GetDirectoryName(game.First.Path);
            var root=game.Second.Where.GameRoot;
            var ui=new Manager(Path.GetDirectoryName(data),app,root);
            hide(ui.Window);
            try
            {
                var token=System.Threading.CancellationToken.None;
                ui.prefs.Roots.Clear();
                ui.games=Library.Read(Discovery.Find(app,new[]{root},false,token,null),app,token,null);
                ui.game=ui.games.Single(g=>g.Key==game.Key);
                var targets=ui.ComparableShelves.Where(s=>s.Key==game.Key).ToArray();
                Require(targets.Length==3,"Archive UI needs two game locations and a sync mirror");
                var records=ui.snapshots.List();
                var archive=ui.ArchiveWindow(records);
                hide(archive.Win);
                T Named<T>(DependencyObject parent,string name) where T:FrameworkElement =>
                    LogicalTreeHelper.FindLogicalNode(parent,name) as T;
                Button Card(Snapshot item)
                {
                    var row=archive.List.Children.OfType<Border>().Single(r=>(r.Tag as Snapshot)?.Id==item.Id);
                    return Named<Button>(row,"ArchiveWrite");
                }
                void Inspect(Window owner,Button button,Snapshot item,bool capture=false,bool commit=false)
                {
                    Require(button!=null && button.IsEnabled && button.IsVisible &&
                        Equals(button.Content,"写入游戏档位"),"Missing archive write action");
                    bool overwrite=item.Generated;
                    bool finished=false;
                    Exception failure=null;
                    var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(60)};
                    var deadline=DateTime.UtcNow.AddSeconds(7);
                    timer.Tick+=(_,__)=>{
                        var w=owner.OwnedWindows.Cast<Window>().FirstOrDefault(x=>x.IsVisible);
                        if(w==null && DateTime.UtcNow<deadline)return;
                        timer.Stop();
                        try
                        {
                            Require(w!=null && w.Title.StartsWith("写入游戏档位"),"Unexpected write dialog: "+w?.Title);
                            w.UpdateLayout();
                            var page=Named<TextBox>(w,"InstallPage");
                            var cell=Named<TextBox>(w,"InstallCell");
                            var review=Named<Button>(w,"InstallReview");
                            Require(page!=null && cell!=null && review!=null,"Missing install controls");
                            Require(page.Text=="2" && cell.Text=="1","First free slot must consider all copies");
                            page.Text="0";
                            Require(!review.IsEnabled,"Zero page accepted");
                            page.Text=overwrite ? "1" : "2";
                            cell.Text="7";
                            Require(!review.IsEnabled,"Cell past the last slot accepted");
                            cell.Text=overwrite ? "1" : "3";
                            var action=overwrite ? "覆盖" : "写入";
                            Require(review.IsEnabled && Equals(review.Content,"核对"+action),"Wrong write preview");
                            if(capture){endFrame();snap(w,"archive-write");}
                            bool reviewed=false;
                            var dismiss=w.Dispatcher.BeginInvoke(new Action(()=>{
                                var confirm=w.OwnedWindows.Cast<Window>().FirstOrDefault(x=>x.IsVisible);
                                if(confirm==null)return;
                                try
                                {
                                    var outer=(DockPanel)confirm.Content;
                                    var list=(StackPanel)((ScrollViewer)outer.Children[2]).Content;
                                    var message=((TextBlock)((Border)list.Children[0]).Child).Text;
                                    var actions=(StackPanel)((DockPanel)outer.Children[1]).Children[0];
                                    var next=actions.Children.OfType<Button>().Single(b=>Equals(b.Content,commit ? "确认"+action : "返回"));
                                    reviewed=confirm.Title.StartsWith("确认"+action) && message.Contains(item.Label) &&
                                        message.Contains(page.Text+"-"+cell.Text+"-LT1.save");
                                    if(reviewed)click(next);
                                }
                                catch(Exception ex){failure=ex;}
                                finally{if(confirm.IsVisible)confirm.Close();}
                            }),DispatcherPriority.ApplicationIdle);
                            try{click(review);}
                            finally{dismiss.Abort();}
                            if(failure!=null)throw failure;
                            Require(reviewed && w.IsVisible,"Review archive plan");
                            if(!commit) Require(review.IsEnabled && !ui.writing,"Cancel write review");
                            else
                            {
                                pump(()=>!ui.writing && ui.scanning==null && !review.IsVisible);
                                var file=page.Text+"-"+cell.Text+"-LT1.save";
                                var incoming=item.Parts.Single().Files.Single().Value;
                                var active=ui.ComparableShelves.Where(s=>s.Key==game.Key).ToArray();
                                Require(active.Length==3 && active.All(s=>s.Files[file].Hash==incoming &&
                                    SaveReader.Read(Path.Combine(s.Path,file)).Hash==incoming),"Archive confirmation and refreshed inventory");
                                string kind=item.Generated ? "路线存档" : "收藏存档";
                                var batch=ui.sync.History().Single(b=>b.Title.StartsWith(kind+" · ") && b.Title.Contains(item.Label));
                                ui.sync.Undo(batch.Id);
                            }
                        }
                        catch(Exception ex){failure=ex;}
                        finally{w?.Close();finished=true;}
                    };
                    // A native error box can block the dispatcher's own timeout. Only the
                    // isolated test process is running this code.
                    using var watchdog=new System.Threading.Timer(_=>{
                        Console.Error.WriteLine("Archive write dialog timed out: "+item.Label);
                        Environment.Exit(1);
                    },null,15000,System.Threading.Timeout.Infinite);
                    timer.Start();
                    try{click(button);pump(()=>finished && owner.IsEnabled);}
                    finally{timer.Stop();}
                    if(failure!=null)throw new Exception("Archive write UI failed",failure);
                }
                Require(Card(records.Single(s=>!s.Favorite))==null,"Whole snapshots cannot write a single slot");
                var auto=records.Single(s=>s.Favorite && s.Parts.Single().Cover.StartsWith("auto-"));
                var route=records.Single(s=>s.Generated);
                var secondRoot=Path.Combine(Path.GetDirectoryName(root),"云海来信-1.4.0-pc");
                var extra=new Shelf {Key=game.Key,Where=new Location {GameRoot=secondRoot,GameTitle=game.Name,
                    SaveId=game.Key,Version="1.4.0",Path=Path.Combine(secondRoot,"game","saves")}};
                var versions=RouteInstall.Choices(auto,app,ui.AllShelves.Concat(new[]{extra}));
                Require(versions.Count==2,"Version chooser options");
                Window.Dispatcher.BeginInvoke(new Action(()=>{
                    var chooser=archive.Win.OwnedWindows.Cast<Window>().Single(x=>x.IsVisible);
                    var host=(DockPanel)chooser.Content;
                    var list=(StackPanel)((ScrollViewer)host.Children[2]).Content;
                    var options=list.Children.OfType<Button>().Where(b=>b.Name=="ChooseArchiveGame").ToArray();
                    Require(chooser.Title.StartsWith("选择游戏版本") && options.Length==2,"Version chooser");
                    click(options[1]);
                }),DispatcherPriority.ApplicationIdle);
                Require(ui.ChooseArchiveTarget(archive.Win,auto,versions)==versions[1],"Explicit version selection");
                Inspect(archive.Win,Card(auto),auto);
                Inspect(archive.Win,Card(route),route,true);
                foreach(var item in records)
                {
                    var part=item.Parts.First();
                    var details=ui.ContentsWindow(item,part,ui.snapshots.Open(item,part),archive);
                    details.Win.Owner=archive.Win;
                    hide(details.Win);
                    var write=Named<Button>(details.Actions,"ArchiveWrite");
                    if(item.Favorite)
                    {
                        Require(write==details.Actions.Children.Cast<UIElement>().Last(),"Details write button order");
                        Inspect(details.Win,write,item);
                    }
                    else Require(write==null,"Whole snapshot details cannot write a single slot");
                    details.Close();
                }
                Inspect(archive.Win,Card(auto),auto,commit:true);
                Inspect(archive.Win,Card(route),route,commit:true);
                archive.Close();
                foreach(var target in targets)
                    Require(!File.Exists(Path.Combine(target.Path,"2-3-LT1.save")) &&
                        target.Files.Values.All(e=>SaveReader.Read(e.Path).Hash==e.Hash),"Cancellation changed game saves");
                Console.WriteLine("Archive write buttons, slots, cancellation, confirm, rescan and undo of new and occupied slots passed.");
            }
            finally{ui.Window.Close();}
        }
    }
}
