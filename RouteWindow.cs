using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SaveManager
{
    partial class Manager
    {
        GameLaunch RouteLauncher(string tool)
        {
            var install=CurrentLauncher();
            string reason=null;
            if (install==null || !Library.IgnoreCase.Equals(install.Shelf.Key,game.Key))
                reason="请先用「启动游戏」旁的箭头选定本游戏的安装版本。";
            else
            {
                try { _=new RouteHost(install); return install; }
                catch (IOException ex) { reason=ex.Message; }
            }
            var p=Dialog(tool,630,380,game.Name);
            p.List.Children.Add(Surface(Paragraph(reason,Ink,15),16));
            p.Actions.Children.Add(Button("关闭",p.Close));
            p.Actions.Children.Add(Space(Button("选择游戏版本",()=>{p.Close(); ChooseLaunch();},"Primary"),l:10));
            p.Show();
            return null;
        }

        void OpenRoutes()
        {
            if (game==null || scanning!=null || writing) return;
            try
            {
                var install=RouteLauncher("生成路线存档");
                if (install==null) return;
                var shelves=ComparableShelves.Where(s=>Library.IgnoreCase.Equals(s.Key,install.Shelf.Key));
                int count=SlotLayout.Inspect(install.Root).Size;
                string slot=RouteEngine.FreeSlot(shelves,snapshots.List(),install.Shelf.Key,count>0 ? count : 6);
                if (RouteEngine.Check(install)==null) RouteWindow(install,slot).Show();
                else UniversalWindow(install,slot).Show();
            }
            catch (Exception e) { Error(e); }
        }

        Popup RouteDialog(string title,string version,string route,double width,double height)
        {
            var p = Dialog("生成路线存档",width,height);
            NameScope.SetNameScope(p.Win,new NameScope());
            var gameInfo = new DockPanel { LastChildFill=false };
            var metadata = Text("   ·   "+version+"   ·   "+route,13,Muted);
            metadata.MaxWidth = 350;
            metadata.ToolTip = metadata.Text;
            // Keep the selected version visible even when the game has a long title.
            var name = Text(title,13,Muted);
            name.ToolTip = title;
            name.MaxWidth = 220;
            gameInfo.Children.Add(name);
            gameInfo.Children.Add(metadata);
            p.Header.Children.Add(Space(gameInfo,t:6));
            var steps = Columns(-1,24,-1,24,-1);
            void Step(int column,string text)
            {
                var label = Text(text,13,Accent,true);
                label.TextAlignment = TextAlignment.Center;
                In(steps,column,label);
            }
            Step(0,"1   在副本中生成存档");
            Step(1,"→");
            Step(2,"2   读档验证后收藏");
            Step(3,"→");
            Step(4,"3   写入游戏（可选）");
            p.List.Children.Add(Space(Box(steps,Lilac,8,new Thickness(6,10,6,10)),r:5,b:12));
            return p;
        }

        static void RouteSource(StackPanel panel,string exe,string space)
        {
            panel.Children.Add(Space(Paragraph($"仅运行可信游戏。请预留{space}，完成或取消后会自动清理副本。"),t:11));
            var path = Text(exe,12,Muted);
            path.ToolTip = exe;
            panel.Children.Add(Space(path,t:3));
        }

        static void RouteStatus(TextBlock status,string message,string color)
        {
            status.Text = message;
            status.ToolTip = message;
            status.Foreground = Paint(color);
        }

        void RouteResult(Popup p,GameLaunch install,string slot,Snapshot saved,TextBlock status)
        {
            var part = saved.Parts.First();
            string folder = snapshots.Folder(saved.Id,part.Side);
            var result = new StackPanel();
            result.Children.Add(Text("已通过读档验证，存档已收藏",17,Success,true));
            result.Children.Add(Space(Paragraph(saved.Label,Ink,15),t:8,b:10));
            var picture = Cover(Path.Combine(folder,part.Cover),part.Files[part.Cover],p.Win,380);
            picture.HorizontalAlignment = HorizontalAlignment.Left;
            result.Children.Add(picture);
            result.Children.Add(Space(Paragraph($"游戏进度未改动。现在关闭也可以，稍后可在「收藏与快照」中找到手动档 {slot}。",Ink),t:12));
            result.Children.Add(Space(Paragraph("想在游戏里继续？点「写入游戏档位」选择空位或替换旧档。写入前会先备份，首次读档时游戏可能提示确认来源。"),t:5));
            result.Children.Add(Space(Paragraph(part.GalleryFields?.Length>0 ?
                "写入档位只保存剧情。要同步本次触发的项目，请退出游戏后到「管理画廊」分析，再点「按路线勾选」。" :
                "写入档位只保存剧情，画廊进度请在「管理画廊」中单独处理。",Muted),t:5));
            p.List.Children.Clear();
            p.List.Children.Add(Space(Surface(result,16),r:5));
            p.Scroll.ScrollToTop();
            RouteStatus(status,$"已收藏   ·   手动 {slot}",Success);
            p.Actions.Children.Clear();
            p.Actions.Children.Add(Button("打开文件夹",() => Reveal(folder),"Plain"));
            p.Actions.Children.Add(Space(Button("关闭",p.Close),l:8));
            var review=Button("预览与恢复",()=>OpenPart(p,saved,part));
            p.Win.RegisterName("RouteReview",review);
            p.Actions.Children.Add(Space(review,l:8));
            var write=Button("写入游戏档位",()=>InstallRoute(p,install,saved),"Primary");
            p.Win.RegisterName("RouteWrite",write);
            p.Actions.Children.Add(Space(write,l:8));
        }

        Popup RouteWindow(GameLaunch install,string slot)
        {
            var p = RouteDialog("《流浪梦魇》第二季",StrayProfile.Version,"专用路线",800,800);
            T Named<T>(T control,string name) where T : FrameworkElement
            {
                control.Name = name;
                p.Win.RegisterName(name,control);
                return control;
            }
            var guide=Named(Button("改用文字攻略",()=>{
                p.Close();
                UniversalWindow(install,slot,true).Show();
            }),"RouteGuide");
            guide.ToolTip="切换到通用路线分析，导入自己的攻略。当前专用路线设置不会带入。";
            var heading=new DockPanel();
            DockPanel.SetDock(guide,Dock.Right);
            heading.Children.Add(guide);
            var title=p.Header.Children[0];
            p.Header.Children.RemoveAt(0);
            heading.Children.Add(title);
            p.Header.Children.Insert(0,heading);
            RadioButton Option(string name,string group,string label,bool selected = false)
            {
                return Named(new RadioButton {
                    Style = (Style)Window.Resources["ThemeOption"], GroupName = group,
                    Content = label, IsChecked = selected
                },name);
            }
            Grid Pair(string title,RadioButton left,RadioButton right)
            {
                var row = Columns(148,-1,8,-1);
                KeyboardNavigation.SetTabNavigation(row,KeyboardNavigationMode.Once);
                In(row,0,Text(title,14,Ink,true));
                In(row,1,left);
                In(row,3,right);
                return row;
            }

            var form = new StackPanel();
            p.List.Children.Add(Space(form,r:5));
            var target = Columns(130,-1,10,-1,10,-1);
            KeyboardNavigation.SetTabNavigation(target,KeyboardNavigationMode.Once);
            var gameEnd = Option("RouteEnd","StopAt","游戏结束",true);
            var chapter1 = Option("RouteChapter1","StopAt","第 1 章末");
            var chapter2 = Option("RouteChapter2","StopAt","第 2 章末");
            In(target,0,Text("剧情终点",16,Ink,true));
            In(target,1,gameEnd);
            In(target,3,chapter1);
            In(target,5,chapter2);
            form.Children.Add(Space(Surface(target,14),b:12));
            var final = new StackPanel();
            final.Children.Add(Row(Text("与雅典娜对峙时，你会怎么做？",16,Ink,true),Space(Text("必选一项",13,Accent,true),l:10)));
            var negotiate = Option("RouteNegotiate","Finale","谈判");
            var leave = Option("RouteLeave","Finale","撤离");
            var fight = Option("RouteFight","Finale","战斗");
            var ending = Columns(-1,10,-1,10,-1);
            KeyboardNavigation.SetTabNavigation(ending,KeyboardNavigationMode.Once);
            var condition = Paragraph("争取救下男孩，随后离开。");
            void Branch(int index,RadioButton option,TextBlock consequence)
            {
                var panel = new StackPanel();
                panel.Children.Add(option);
                panel.Children.Add(Space(consequence,3,6,3));
                In(ending,index,panel);
            }
            Branch(0,negotiate,condition);
            Branch(2,leave,Paragraph("带金星离开，避免正面冲突。"));
            Branch(4,fight,Paragraph("正面迎战，默库里会死亡。",Warning));
            final.Children.Add(Space(ending,t:12));
            var finale = Surface(final,16);
            form.Children.Add(finale);

            var options = new StackPanel();
            options.Children.Add(Row(Text("角色与路线偏好",16,Ink,true),Space(Text("可保留默认值",13,Muted),l:10)));
            options.Children.Add(Space(Paragraph("通过开场问答重设第一季经历，不需要旧档。其余选项会自动完成，兼顾属性和支线。"),t:4,b:12));
            var player = Named(Field(""),"RoutePlayer");
            player.MaxLength = 20;
            var name = Columns(148,-1,8,-1);
            In(name,0,Text("主角姓名",14,Ink,true));
            In(name,1,player);
            In(name,3,Space(Text("留空使用默认名 Zycris",13,Muted),l:5));
            options.Children.Add(name);
            var prior = Option("RoutePriorFight","PriorAthena","曾经对抗 · 无法谈判");
            var spare = Option("RouteSpare","Specter","放过",true);
            var focus = Option("RouteFocus","Points","森托利亚 +4");
            var bold = Option("RouteBold","Venus","强势");
            options.Children.Add(Space(Pair("第一季 · 雅典娜",Option("RoutePriorLeave","PriorAthena","当时离开",true),prior),t:9));
            options.Children.Add(Space(Pair("第一季 · 幽灵",spare,Option("RouteKill","Specter","击杀")),t:9));
            var later = new StackPanel();
            later.Children.Add(Space(Pair("第二季 · 属性分配",Option("RouteBalanced","Points","托尔、森托利亚各 +2",true),focus),t:9));
            later.Children.Add(Space(Pair("第二季 · 对待金星",Option("RouteGentle","Venus","温和",true),bold),t:9));
            options.Children.Add(later);
            form.Children.Add(Space(Surface(options,16),t:12));
            RouteSource(form,install.Exe," 4 GB 空间");

            CancellationTokenSource active = null;
            var status = Named(Paragraph("请选择一个对峙分支。"),"RouteStatus");
            status.MaxHeight = 64;
            status.VerticalAlignment = VerticalAlignment.Center;
            p.Bottom.Children.Add(Space(status,r:12));
            var cancel = Named(new Button { Content = "取消" },"RouteCancel");
            var start = Named(new Button { Content = "开始生成", Style = (Style)Window.Resources["Primary"] },"RouteStart");
            p.Actions.Children.Add(cancel);
            p.Actions.Children.Add(Space(start,l:10));
            void StatusLine(string message,string color) => RouteStatus(status,message,color);
            void Validate()
            {
                if (active != null) return;
                bool first = chapter1.IsChecked==true;
                finale.Visibility=later.Visibility=Show(!first);
                finale.IsEnabled=later.IsEnabled=!first;
                bool unavailable = prior.IsChecked == true;
                if (unavailable) negotiate.IsChecked = false;
                negotiate.IsEnabled = !unavailable;
                negotiate.Opacity = unavailable ? .48 : 1;
                condition.Text = unavailable ? "第一季曾对抗，无法谈判。" : "争取救下男孩，随后离开。";
                condition.Foreground = Paint(unavailable ? Warning : Muted);
                bool invalid = player.Text.Length > player.MaxLength || player.Text.Any(c => char.IsControl(c) || "[]{}".IndexOf(c) >= 0);
                bool selected = negotiate.IsChecked == true || leave.IsChecked == true || fight.IsChecked == true;
                start.IsEnabled = (first || selected) && !invalid;
                string route = negotiate.IsChecked == true ? "谈判" : leave.IsChecked == true ? "撤离" : "战斗";
                StatusLine(invalid ? "姓名最多 20 字，不能包含方括号、花括号或控制字符。" :
                    first ? $"第 1 章末   ·   收藏为手动档 {slot}，不会自动写入游戏" :
                    !selected ? (unavailable ? "第一季曾对抗雅典娜，请选「撤离」或「战斗」。" : "请先选择对峙分支。") :
                    $"{route}路线   ·   收藏为手动档 {slot}，不会自动写入游戏",invalid ? Danger : Muted);
            }
            foreach (var option in new[] { negotiate,leave,fight,prior,gameEnd,chapter1,chapter2 }) option.Checked += (_,__) => Validate();
            prior.Unchecked += (_,__) => Validate();
            player.TextChanged += (_,__) => Validate();
            Validate();
            void Stop()
            {
                if (active == null || active.IsCancellationRequested) return;
                cancel.IsEnabled = false;
                StatusLine("正在停止本次生成…",Muted);
                active.Cancel();
            }
            p.Win.Closing += (_,e) => {
                if (active != null) { e.Cancel = true; Stop(); }
            };
            cancel.Click += (_,__) => { if (active == null) p.Close(); else Stop(); };
            start.Click += async (_,__) => {
                if (writing || scanning != null || active != null || !start.IsEnabled) return;
                Validate();
                if (!start.IsEnabled) return;
                var choices = new RouteChoices {
                    Chapter = chapter1.IsChecked == true ? 1 : chapter2.IsChecked == true ? 2 : 0,
                    Player = player.Text.Trim(), Ending = negotiate.IsChecked == true ? "negotiate" :
                        leave.IsChecked == true ? "leave" : "fight",
                    PriorFight = prior.IsChecked == true, Spare = spare.IsChecked == true,
                    Focus = focus.IsChecked == true, Bold = bold.IsChecked == true
                };
                using var source = new CancellationTokenSource();
                active = source;
                writing = true;
                guide.IsEnabled = form.IsEnabled = start.IsEnabled = false;
                cancel.Content = "停止生成";
                start.Content = "生成中…";
                StatusLine("正在准备独立副本…",Accent);
                IProgress<string> report = new Progress<string>(message => {
                    if (source == active && !source.IsCancellationRequested) StatusLine(message,Accent);
                });
                Snapshot saved = null;
                try
                {
                    saved = await Task.Run(() => RouteEngine.Generate(install,choices,snapshots,slot,report.Report,source.Token));
                    if (saved != null && p.Win.IsVisible) RouteResult(p,install,slot,saved,status);
                }
                catch (OperationCanceledException) { StatusLine("本次生成已取消。",Muted); }
                catch (Exception ex)
                {
                    StatusLine(saved == null ? ex.Message : "存档已保存，请到「收藏与快照」查看。" + ex.Message,Danger);
                }
                finally
                {
                    active = null;
                    writing = false;
                    cancel.Content = saved == null ? "取消" : "关闭";
                    start.Content = "开始生成";
                    cancel.IsEnabled = true;
                    guide.IsEnabled = form.IsEnabled = start.IsEnabled = saved == null;
                }
            };
            return p;
        }
    }
}
