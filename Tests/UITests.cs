using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SaveManager
{
    static class UITests
    {
        static void TestThemePreferences(string tempRoot)
        {
            string file = Path.Combine(tempRoot,"legacy-theme.json");
            if (Preferences.Load(file).Theme != "System") throw new Exception("New preferences should follow Windows");
            foreach (string theme in new[] { "", ",\"Theme\":\"unknown\"", ",\"Theme\":null" })
            {
                File.WriteAllText(file,"{\"Selected\":\"keep\",\"SearchDrives\":false" + theme + "}");
                var old = Preferences.Load(file);
                if (old.LoadFailed || old.Theme != "System" || old.Selected != "keep" || old.SearchDrives)
                    throw new Exception("Missing or invalid theme must not discard other preferences");
            }
            // Make the baseline screenshots independent of the machine running the test.
            new Preferences { Theme = "Light" }.Save(Path.Combine(tempRoot,"Data","settings.json"));
        }

        public static void Run(string tempRoot)
        {
            try
            {
                TestThemePreferences(tempRoot);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                // Only the labels shown by Settings use these sample paths. Scanning is disabled.
                var ui = new Manager(tempRoot,@"%AppData%\RenPy",@"E:\Games");
                app.Dispatcher.BeginInvoke(new Action(() => {
                    ui.VerifyUI(tempRoot);
                    Manager.CheckThemeRestart(tempRoot);
                    app.Shutdown();
                }));
                app.Run();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                Environment.Exit(1);
            }
        }
    }

    partial class Manager
    {
        internal static void CheckThemeRestart(string tempRoot)
        {
            string home = Path.Combine(tempRoot,"startup-theme");
            string config = Path.Combine(home,"Data","settings.json");
            foreach (string mode in new[] { "Dark","Light","System" })
            {
                new Preferences { Theme = mode, SearchDrives = false }.Save(config);
                var manager = new Manager(home,false);
                bool expected = mode == "Dark" || (mode == "System" && WindowsUsesDark());
                if (manager.prefs.Theme != mode || isDark != expected ||
                    (Paint(Ink).Color.R > 128) != expected)
                    throw new Exception("Wrong palette on start " + mode);
                manager.Window.Close();
            }
            Console.WriteLine("Restored all three modes. Windows app color = " + (WindowsUsesDark() ? "dark" : "light"));
        }

        public void VerifyUI(string tempRoot)
        {
            void Pump(Func<bool> done)
            {
                var timeout = DateTime.UtcNow.AddSeconds(8);
                while (!done())
                {
                    if (DateTime.UtcNow > timeout) throw new Exception("UI operation timed out");
                    var frame = new DispatcherFrame();
                    Window.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false), DispatcherPriority.ApplicationIdle);
                    Dispatcher.PushFrame(frame);
                    System.Threading.Thread.Sleep(10);
                }
            }
            void EndFrame()
            {
                var complete = DateTime.UtcNow.AddMilliseconds(210);
                Pump(() => DateTime.UtcNow > complete);
            }
            void Snap(FrameworkElement win, string filename)
            {
                win.UpdateLayout();
                var surface = new RenderTargetBitmap((int)win.ActualWidth,(int)win.ActualHeight,96,96,PixelFormats.Pbgra32);
                surface.Render(win);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(surface));
                using var f = File.Create(Path.Combine(tempRoot,filename + ".png"));
                encoder.Save(f);
            }
            void PreviewMenu(FrameworkElement control, string filename)
            {
                control.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                control.Arrange(new Rect(control.DesiredSize));
                Snap(control,filename);
            }
            void CheckHit(Button button)
            {
                var hit = Window.InputHitTest(Center(button)) as DependencyObject;
                while (hit != null && hit != button) hit = VisualTreeHelper.GetParent(hit);
                if (hit == null) throw new Exception("Button obscured " + button.Name + " " + button.Content);
            }
            void Hide(Window win)
            {
                win.WindowStartupLocation = WindowStartupLocation.Manual;
                win.Left = -6200;
                win.Top = -3000;
                win.ShowInTaskbar = false;
                win.ShowActivated = false;
                win.Show();
            }
            void Capture(string name, Action action)
            {
                Window.Dispatcher.BeginInvoke(new Action(() => {
                    var modal = Window.OwnedWindows.Cast<Window>().First();
                    if (name == "reassign" || name == "delete" || name == "conflict" || name == "drop" ||
                        name.StartsWith("occupied") || name == "dark-occupied") EndFrame();
                    Snap(modal,name);
                    modal.Close();
                }),DispatcherPriority.ApplicationIdle);
                action();
            }
            void Draw()
            {
                Window.UpdateLayout();
                ResizeCards();
                Window.UpdateLayout();
                LoadVisible();
                var timeout = DateTime.UtcNow.AddSeconds(6);
                var viewport = Get<ScrollViewer>("Scroll");
                bool OnScreen(Tile t)
                {
                    double y = t.Control.TranslatePoint(new Point(0,0),viewport).Y;
                    return y > -100 && y < viewport.ViewportHeight;
                }
                while (tiles.Any(t => OnScreen(t) && !t.Loading) || tiles.Any(t => t.Loading && t.Picture.Child != null))
                {
                    if (DateTime.UtcNow > timeout) throw new Exception("Thumbnail display failed " + string.Join(",",
                        tiles.Where(t => t.Picture.Child != null).Take(4).Select(t => $"{t.Slot.Id} loading={t.Loading} png={t.Slot.Best.HasPreview} {t.Slot.Best.Error}")));
                    var frame = new DispatcherFrame();
                    Window.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false), DispatcherPriority.ApplicationIdle);
                    Dispatcher.PushFrame(frame);
                    System.Threading.Thread.Sleep(10);
                }
                Window.UpdateLayout();
            }

            games = Fixtures.Create(tempRoot);
            var installation = games[0].Second.Where;
            Fixtures.WindowIcon(installation.GameRoot,0);
            Fixtures.WindowIcon(games[1].Second.Where.GameRoot,2);
            installation.Launchers = new[] { Path.Combine(installation.GameRoot, "CloudLetters.exe"),
                Path.Combine(installation.GameRoot,"CloudLetters-32.exe") };
            var profile = games[0].First;
            var syncDir = Directory.CreateDirectory(Path.Combine(profile.Path,"sync")).FullName;
            foreach (var pair in profile.Files) File.Copy(pair.Value.Path,Path.Combine(syncDir,pair.Key));
            var sMirror = new Shelf { Where = new Location { Path=syncDir,GameTitle=profile.Title },
                IsSync = true, Key = profile.Key };
            foreach (var file in Directory.EnumerateFiles(syncDir)) sMirror.Files.Add(Path.GetFileName(file),SaveReader.Read(file));
            profile.Mirror = sMirror;
            File.WriteAllText(Path.Combine(installation.GameRoot,"game","gui.rpy"),
                "define gui.file_slot_cols = 3\ndefine gui.file_slot_rows = 2\n");
            Hide(Window);
            hwnd = new System.Windows.Interop.WindowInteropHelper(Window).Handle;
            if (String.IsNullOrEmpty(Environment.GetEnvironmentVariable("RENPY_QA_DESKTOP")))
            {
                SetHotkey(true);
                Console.WriteLine(hotkey ? "Registered Ctrl+Alt+F9" : "Hotkey already in use");
                SetHotkey(false);
            }
            Select(games[0]);
            Draw();
            Border Avatar(int index) => (Border)((DockPanel)((Button)Get<StackPanel>("Games").Children[index]).Content).Children[0];
            Pump(() => Avatar(0).Child is Image && Avatar(1).Child is Image);
            if (!(Avatar(2).Child is TextBlock) || ((Image)Avatar(0).Child).Source == ((Image)Avatar(1).Child).Source)
                throw new Exception("Sidebar artwork and fallback");
            if (Window.Title != "Ren’Py 游戏库" || !Txt("Subtitle").Text.Contains(Date(slots.Single(s => s.Id == "1-6").Best)))
                throw new Exception("Name / latest save timestamp");
            void CheckGrid(string expected)
            {
                var got = string.Join(",",tiles.Select(t => t.Slot.Id));
                var sections = Get<StackPanel>("Cards").Children;
                var panels = sections.OfType<Panel>().Where(c => c is WrapPanel || c == pageGrid).ToList();
                if (expected != got || sections.Count != panels.Count * 2 ||
                    !panels.Select(c => (SlotKind)c.Tag).SequenceEqual(tiles.Select(t => t.Slot.Kind).Distinct()) ||
                    panels.Any(c => c.Children.OfType<Button>().Count() != tiles.Count(t => t.Slot.Kind == (SlotKind)c.Tag)))
                    throw new Exception("Wrong gallery sequence or section boundaries " + got);
            }
            const string normal = "1-1,1-2,1-3,1-4,1-5,1-6,auto-1,auto-2,auto-3,auto-4,quick-1,quick-2";
            CheckGrid(normal);
            Snap(Window,"main");
            PreviewMenu(tiles[0].Control.ContextMenu,"slot-menu");
            PreviewMenu(new ToolTip { Content = tiles[0].Control.ToolTip }, "card-tip");
            // Exercise the form only. The fixture has no executable and never starts a route.
            var routeGame = new GameLaunch { Exe = @"E:\Games\Stray Incubus\StrayIncubus.exe" };
            void TestRouteWindow()
            {
                var before = snapshots.List().Count;
                var p = RouteWindow(routeGame,"2-1");
                Hide(p.Win);
                T Control<T>(string name) where T : FrameworkElement =>
                    p.Win.FindName("Route" + name) as T ?? throw new Exception("Missing route control " + name);
                RadioButton Choice(string name) => Control<RadioButton>(name);
                var start = Control<Button>("Start");
                var cancel = Control<Button>("Cancel");
                var player = Control<TextBox>("Player");
                var talk = Choice("Negotiate");
                var fight = Choice("Fight");
                var leave = Choice("Leave");
                bool NoEnding() => talk.IsChecked == false && fight.IsChecked == false && leave.IsChecked == false;
                Require(NoEnding() && !start.IsEnabled && cancel.IsEnabled,"No implicit route ending");
                Require(new[] { "PriorLeave","Spare","Balanced","Gentle" }.All(x => Choice(x).IsChecked == true),
                    "Route preference defaults");
                Require(Choice("End").IsChecked==true,"Default route end");
                Choice("Chapter1").IsChecked=true;
                Require(start.IsEnabled && !fight.IsEnabled && !Choice("Focus").IsEnabled &&
                    Choice("Spare").IsEnabled && Control<TextBlock>("Status").Text.Contains("第 1 章"),"No future choices for chapter 1");
                Snap(p.Win,"route-first");
                Choice("Chapter2").IsChecked=true;
                Require(!start.IsEnabled && talk.IsEnabled && Choice("Focus").IsEnabled,"Chapter 2 requires a branch");
                Choice("End").IsChecked=true;
                talk.IsChecked = true;
                Require(start.IsEnabled && player.Text == "" && player.MaxLength == 20,"Default route name");
                foreach (string bad in new[] { "测试[角色]","主角{color}","错误\u0001",new string('甲',21) })
                {
                    player.Text = bad;
                    Require(!start.IsEnabled,"Invalid route name");
                }
                player.Text = "星河";
                Require(player.Text == "星河" && start.IsEnabled && Control<TextBlock>("Status").Text.Contains("2-1"),
                    "Chinese route name and destination slot");
                Snap(p.Win,"route");
                Choice("PriorFight").IsChecked = true;
                Require(!talk.IsEnabled && NoEnding() && !start.IsEnabled,"Prior fight must clear an incompatible negotiation");
                Require(Control<TextBlock>("Status").Text.Contains("撤离") && Control<TextBlock>("Status").Text.Contains("战斗"),
                    "Explain which branches remain available");
                Choice("PriorLeave").IsChecked = true;
                Require(talk.IsEnabled && NoEnding() && !start.IsEnabled,"Do not restore an ending without confirmation");
                leave.IsChecked = true;
                Choice("PriorFight").IsChecked = true;
                Require(leave.IsChecked == true && !talk.IsEnabled && start.IsEnabled,"Retreat remains available");
                fight.IsChecked = true;
                Choice("Kill").IsChecked = Choice("Focus").IsChecked = Choice("Bold").IsChecked = true;
                Require(fight.IsChecked == true && leave.IsChecked == false && start.IsEnabled &&
                    new[] { "Spare","Balanced","Gentle" }.All(x => Choice(x).IsChecked == false),
                    "Exclusive branch and independent route preferences");
                Click(cancel);
                Require(!p.Win.IsVisible && !writing && snapshots.List().Count == before,"Cancel must leave the archive unchanged");
                Console.WriteLine("Route choices, name validation and cancel passed without launching a game.");
            }
            TestRouteWindow();
            var generic=new GameLaunch {
                Exe=@"E:\Games\HarborProbe\HarborProbe.exe",
                Shelf=new Shelf { Where=new Location { GameTitle="海港来信",Version="1.9.0",GameRoot=@"E:\Games\HarborProbe" } }
            };
            void TestGenericRouteWindow()
            {
                var before=snapshots.List().Count;
                var p=UniversalWindow(generic,"2-1");
                Hide(p.Win);
                var smart=(RadioButton)p.Win.FindName("AutoSmart");
                var each=(RadioButton)p.Win.FindName("AutoEach");
                var status=(TextBlock)p.Win.FindName("AutoStatus");
                var start=(Button)p.Win.FindName("AutoStart");
                Require(smart.IsChecked==true && each.IsChecked==false && status.Text.Contains("自动推荐") &&
                    status.Text.Contains("2-1") && start.IsEnabled,"Default automatic route and archive slot");
                var end=(RadioButton)p.Win.FindName("AutoEnd");
                var chapter=(RadioButton)p.Win.FindName("AutoChapter");
                Require(end.IsChecked==true && chapter.IsChecked==false,"Fresh generation should run to the end");
                Snap(p.Win,"universal");
                chapter.IsChecked=true;
                Require(start.Content.ToString().Contains("章节") && smart.IsChecked==true,"Chapter selection is independent of route mode");
                Snap(p.Win,"universal-chapter");
                int selected=-1;
                var picker=ChapterWindow(Enumerable.Range(1,12).Select(i=>$"第 {i} 章").ToArray(),i=>selected=i);
                picker.Win.Owner=p.Win;
                Hide(picker.Win);
                var apply=(Button)picker.Win.FindName("ChooseChapter");
                Require(!apply.IsEnabled,"Chapter picker must wait for an explicit choice");
                ((RadioButton)picker.Win.FindName("Chapter2")).IsChecked=true;
                Snap(picker.Win,"chapters");
                Click(apply);
                Require(selected==2,"Chapter picker index");
                each.IsChecked=true;
                Require(chapter.IsChecked==true && each.IsChecked==true,"Mode change must preserve the stop point");
                end.IsChecked=true;
                Require(smart.IsChecked==false && status.Text.Contains("每步手动") && status.Text.Contains("2-1"),
                    "Prompt at every choice without changing slot");
                smart.IsChecked=true;
                Require(each.IsChecked==false && status.Text.Contains("自动推荐"),"Return to automatic mode");
                p.Win.Height=p.Win.MinHeight;
                p.Win.Width=p.Win.MinWidth;
                EndFrame();
                p.Win.UpdateLayout();
                Require(p.Scroll.ScrollableHeight>0 && p.Scroll.ViewportHeight>0 && start.IsVisible,
                    "Small route window scrolls while actions remain visible");
                Click((Button)p.Win.FindName("AutoCancel"));

                string answer=null;
                var menu=BranchWindow(new RoutePrompt { kind="menu",number=3,pick=0,
                    options=new[]{"左","右"},reasons=new[]{"path_left · 约 3 句剧情","path_right · 约 3 句剧情"} },v=>answer=v);
                Hide(menu.Win);
                var buttons=menu.List.Children.OfType<Button>().ToArray();
                Require(answer==null && buttons.Length==2 &&
                    buttons.All(x=>!System.Windows.Automation.AutomationProperties.GetName(x).Contains("建议")),
                    "Indistinguishable options do not imply a recommendation");
                Click(buttons[1]);
                Require(answer=="1" && !menu.Win.IsVisible,"Branch selection keeps the original option index");
                answer=null;
                var input=BranchWindow(new RoutePrompt { kind="text",options=new[]{"小舟"},question="名字？" },v=>answer=v);
                Hide(input.Win);
                var field=input.List.Children.OfType<TextBox>().Single();
                var send=input.Actions.Children.OfType<Button>().Single(x=>x.IsDefault);
                Require(send.IsEnabled && field.Text=="小舟","Keep game input defaults");
                field.Text="[invalid]";
                Require(!send.IsEnabled && answer==null,"Block input with markup");
                field.Text="海风";
                Require(send.IsEnabled,"Allow plain input");
                Click(send);
                Require(answer=="海风" && !writing && snapshots.List().Count==before,
                    "Route UI checks must not create saves");
                foreach (var kind in new[]{"menu","screen","text"})
                {
                    answer=null;
                    var prompt=BranchWindow(new RoutePrompt {kind=kind,number=2,pick=0,
                        options=new[]{"前进","返回"},reasons=new[]{"前往下一站","原路返回"}},v=>answer=v);
                    prompt.Win.Width=prompt.Win.MinWidth;
                    Hide(prompt.Win);
                    prompt.Win.UpdateLayout();
                    var manual=prompt.Actions.Children.OfType<Button>().Single(b=>b.Content as string=="在游戏中操作");
                    Require(manual.IsEnabled && prompt.Actions.ActualWidth<prompt.Bottom.ActualWidth,
                        "Manual takeover action must fit the narrowest prompt");
                    Click(manual);
                    Require(answer==ManualSession.ManualAnswer && !prompt.Win.IsVisible,
                        "Manual takeover should return a distinct answer for "+kind);
                }
            }
            TestGenericRouteWindow();
            void TestGuide(string prefix)
            {
                const string sample="选择：帮忙修船\r\n点击：港口\r\n点击：灯塔\r\n输入：0185\r\n按键：空格\r\n手动：拼好地图\r\n选择：东岸\r\n选择：打开木箱\r\n选择：返回港口";
                var p=UniversalWindow(generic,"2-1",true);
                Hide(p.Win);
                Button Find(string name)=>(Button)p.Win.FindName(name);
                var start=Find("AutoStart");
                var guided=(RadioButton)p.Win.FindName("AutoGuide");
                Require(guided.IsChecked==true && !start.IsEnabled,"Guide mode needs a checked plan");
                void Edit(Action<Window> run)
                {
                    p.Win.Dispatcher.BeginInvoke(new Action(()=>{
                        var editor=p.Win.OwnedWindows.Cast<Window>().Single(w=>w.IsVisible);
                        try { run(editor); }
                        finally { if(editor.IsVisible) editor.Close(); }
                    }));
                    Click(Find("GuideEdit"));
                }
                Edit(editor=>{
                    Button Btn(string name)=>(Button)editor.FindName("Guide"+name);
                    var input=(TextBox)editor.FindName("GuideText");
                    var rows=(StackPanel)editor.FindName("GuidePreview");
                    var accept=Btn("Accept");
                    Require(!accept.IsEnabled,"Empty import disabled");
                    input.Text="选择：旧值";
                    input.Text=sample;
                    Pump(()=>accept.IsEnabled);
                    Require(rows.Children.Count==8 && Btn("Next").IsEnabled,"Guide preview paginated");
                    Snap(editor,prefix+"guide-editor");
                    Click(Btn("Next"));
                    Require(rows.Children.Count==1 && !Btn("Next").IsEnabled,"Guide last page");
                    Click((Button)rows.Children[0]);
                    Require(input.SelectedText.Contains("返回港口"),"Guide preview jumps to source line");
                    Click(Btn("Back"));
                    string before=input.Text;
                    Click(Btn("Simplify"));
                    Pump(()=>accept.IsEnabled);
                    Require(input.Text!=before && Btn("Next").IsEnabled && Btn("Simplify").Content as string=="恢复原文",
                        "Reformat as one instruction per line");
                    Click(Btn("Simplify"));
                    Pump(()=>accept.IsEnabled);
                    Require(input.Text==before && Btn("Next").IsEnabled,"Undo guide simplification");
                    editor.Width=editor.MinWidth;
                    editor.Height=editor.MinHeight;
                    editor.UpdateLayout();
                    Require(accept.ActualWidth>0 && accept.IsVisible,"Guide action visible on small screens");
                    Click(accept);
                });
                Require(start.IsEnabled && Find("GuideRemove").IsVisible,"Plan accepted");
                Snap(p.Win,prefix+"guide");
                Edit(editor=>{
                    var input=(TextBox)editor.FindName("GuideText");
                    input.Text="按键：F4\r\n"+string.Join("\r\n",Enumerable.Range(1,33).Select(i=>"选择：站点 "+i));
                    Pump(()=>((Button)editor.FindName("GuideAccept")).IsEnabled);
                    editor.UpdateLayout();
                    var host=(ScrollViewer)input.Template.FindName("PART_ContentHost",input);
                    Require(host.ComputedVerticalScrollBarVisibility==Visibility.Visible,"Long guides scroll inside the editor");
                    Require(((Expander)editor.FindName("GuideWarnings")).IsVisible,"Unrecognized keys produce visible warnings");
                    var pages=(ComboBox)editor.FindName("GuidePage");
                    Require(pages.IsVisible && pages.Items.Count==5,"Long guides support page selection");
                    pages.SelectedIndex=4;
                    var rows=(StackPanel)editor.FindName("GuidePreview");
                    Click((Button)rows.Children[0]);
                    Require(input.SelectedText=="选择：站点 33","Jump to a line on a distant page");
                    input.SelectedText="选择：终点";
                    Pump(()=>((Button)editor.FindName("GuideExport")).IsEnabled);
                    Require(pages.SelectedIndex==4 && rows.Children.Count==1,"Editing should not reset the page");
                    Snap(editor,prefix+"guide-long");
                    Click((Button)editor.FindName("GuideClear"));
                    Require(!((Button)editor.FindName("GuideAccept")).IsEnabled,"Edit invalidates stale plan");
                    Click((Button)editor.FindName("GuideCancel"));
                });
                Require(start.IsEnabled,"Cancelling an edit preserves earlier guide");
                ((RadioButton)p.Win.FindName("AutoSmart")).IsChecked=true;
                Require(!Find("GuideEdit").IsVisible && start.IsEnabled,"No guide in automatic mode");
                guided.IsChecked=true;
                Require(start.IsEnabled,"Can return to previous guide");
                Click(Find("GuideRemove"));
                Require(!start.IsEnabled,"Removed guide cannot run");

                var plan=GuidePlan.Parse(sample);
                var cursor=new GuideSession(plan);
                var status=(TextBlock)p.Win.FindName("AutoStatus");
                var handoff=ManualControls(p,status,start,"在游戏里完成拼图。",()=>{},()=>{},()=>{},cursor,GuideLabels(plan));
                Hide(handoff.Panel);
                var tool=(ComboBox)handoff.Panel.FindName("GuideNext");
                var main=(ComboBox)p.Win.FindName("GuideNext");
                tool.SelectedIndex=6;
                Require(cursor.Position==6 && main.SelectedIndex==6,"Synchronized guide position");
                Snap(handoff.Panel,prefix+"guide-manual");
                main.SelectedIndex=plan.Steps.Length;
                Require(cursor.Position==plan.Steps.Length && tool.SelectedIndex==plan.Steps.Length,"End of guide");
                Click((Button)handoff.Panel.FindName("ManualResume"));
                Require(!tool.IsEnabled && !main.IsEnabled,"Position frozen on resume");
                handoff.Dismiss();
                Require(p.Win.FindName("GuideNext")==null,"No stale position control");
                p.Close();
                string result=null;
                var prompt=BranchWindow(new RoutePrompt {kind="menu",number=2,pick=0,
                    options=new[]{"左","右"},reasons=new[]{"",""},GuideSkip=true,
                    GuideHint="攻略没有匹配到此处的选项。"},answer=>result=answer);
                Hide(prompt.Win);
                Click((Button)prompt.Win.FindName("GuideSkip"));
                Require(!prompt.Win.IsVisible && result==GuideSession.Skip,"Skip exactly one instruction");
                Console.WriteLine("Guide preview, correction, cancellation, choice fallback and step adjustment passed.");
            }
            TestGuide("");
            void TestManualControls(string prefix)
            {
                var p=UniversalWindow(generic,"2-1");
                p.Win.Width=p.Win.MinWidth;
                Hide(p.Win);
                var status=(TextBlock)p.Win.FindName("AutoStatus");
                var begin=(Button)p.Win.FindName("AutoStart");
                begin.Content="生成中…";
                begin.IsEnabled=false;
                ((Button)p.Win.FindName("AutoCancel")).Content="停止生成";
                int shows=0,resumes=0,stops=0;
                (Window Panel,Action Dismiss) HandOff()=>ManualControls(p,status,begin,
                    "需要在地图上选择下一站。",()=>shows++,()=>resumes++,()=>stops++);
                Button Main(string text)=>p.Actions.Children.OfType<Button>().Single(b=>b.Content as string==text);
                var first=HandOff();
                var panel=first.Panel;
                Require(panel.Owner==p.Win && !panel.ShowActivated && !panel.ShowInTaskbar &&
                    panel.Left+panel.Width<=SystemParameters.WorkArea.Right && panel.Top>=SystemParameters.WorkArea.Top,
                    "Manual controls belong to the route window and open without activating it");
                Hide(panel);
                Snap(panel,prefix+"manual");
                var resume=(Button)panel.FindName("ManualResume");
                var show=(Button)panel.FindName("ManualShow");
                var mainResume=Main("继续自动跑");
                var mainShow=Main("显示游戏");
                p.Win.UpdateLayout();
                Require(begin.Visibility==Visibility.Collapsed && status.ActualWidth>120,
                    "Fallback controls must leave room for status at minimum width");
                Click(resume);
                Click(mainResume);
                Click(show);
                Require(resumes==1 && !resume.IsEnabled && !mainResume.IsEnabled && shows==1 &&
                    status.Text.Contains("完成当前互动"),"Only request resume once and keep the game reachable");
                Snap(panel,prefix+"manual-pending");
                first.Dismiss();
                Require(!panel.IsVisible && begin.IsVisible,"Dismiss the panel and restore automatic controls");
                var second=HandOff();
                Hide(second.Panel);
                Click(mainShow);
                Click(mainResume);
                Require(shows==1 && resumes==1,"Expired buttons cannot affect the next handoff");
                second.Panel.Close();
                Require(stops==0 && p.Win.IsVisible,"Closing the tool window must not stop generation");
                Click(Main("显示游戏"));
                Click(Main("继续自动跑"));
                Require(shows==2 && resumes==2,"Main window controls survive dismissing the tool window");
                second.Dismiss();
                var third=HandOff();
                Hide(third.Panel);
                Click((Button)third.Panel.FindName("ManualStop"));
                third.Dismiss();
                Require(stops==1 && p.Actions.Children.Count==2,"Explicit stop and cleanup of manual controls");
                p.Close();
            }
            TestManualControls("");
            Capture("unlock",GalleryUnlockWindow(generic).Show);
            void TestPicker(string prefix)
            {
                var data=new GalleryReport {
                    enabled=new[]{"Image shore","Replay harbor"},
                    entries=new[] {
                        new GalleryEntry{kind="图片画廊",name="海岸 · 黎明",fields=new[]{"Image shore"}},
                        new GalleryEntry{kind="图片画廊",name="灯塔 · 夜晚",fields=new[]{"Image night"}},
                        new GalleryEntry{kind="剧情回放",name="旧港的约定",fields=new[]{"Replay harbor","persistent.gallery_harbor"}},
                        new GalleryEntry{kind="音乐室",name="远航",fields=new[]{"Music voyage"}} }
                };
                GallerySelection selection=null;
                var picker=GalleryPicker(data,new[]{@"E:\Games\Harbor\game\saves\persistent",@"%AppData%\RenPy\Harbor\persistent"},choice=>selection=choice);
                Hide(picker.Win);
                System.Collections.Generic.IEnumerable<T> Descendants<T>(DependencyObject obj) where T:DependencyObject
                {
                    for (int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++) {
                        var child=VisualTreeHelper.GetChild(obj,i);
                        if(child is T t) yield return t;
                        foreach(var descendant in Descendants<T>(child))yield return descendant;
                    }
                }
                Button Find(string text) {
                    picker.Win.UpdateLayout();
                    return Descendants<Button>(picker.Win).First(b=>b.IsVisible && b.Content as string==text);
                }
                Require(!Find("回锁所选").IsEnabled && !Find("解锁所选").IsEnabled,"No default gallery action");
                Click(Find("本组全选"));
                Snap(picker.Win,prefix+"picker");
                var search=Descendants<TextBox>(picker.Win).First();
                search.Text="音乐室";
                Click(Find("全选匹配项"));
                search.Clear();
                Click(Find("回锁所选"));
                Snap(picker.Win,prefix+"relock");
                Require(selection==null,"Relock needs a second confirmation");
                Click(Find("返回选择"));
                Click(Find("解锁所选"));
                Click(Find("备份并解锁"));
                Require(!selection.relock && selection.fields.SequenceEqual(new[]{"Image shore","Image night","Music voyage"}),"Filtered selection survives review");
            }
            TestPicker("");
            TestGalleryRoutes(Hide, Snap);
            Capture("branch",BranchWindow(new RoutePrompt {kind="menu",number=2,pick=1,
                question="风向变了，我们从哪边入港？",options=new[]{"西边的旧港","东边的灯塔"},
                reasons=new[]{"west_pier · trail · 约 3 句剧情","east_pier · trail · 约 5 句剧情"},
                at=new object[]{"game/script.rpy",22}},_=>{}).Show);
            void TestAppearance()
            {
                var card = tiles[0].Control;
                var grid = pageGrid;
                var shot = ((ImageBrush)tiles[0].Picture.Background).ImageSource;
                var icon = ((Image)Avatar(0).Child).Source;
                bool systemDark = false;
                systemUsesDark = () => systemDark;

                void NotifyWindowsTheme(int message,bool dark)
                {
                    systemDark = dark;
                    bool handled = false;
                    ThemeHook(hwnd,message,IntPtr.Zero,IntPtr.Zero,ref handled);
                    EndFrame();
                }
                bool Dark(Brush brush)
                {
                    var c = ((SolidColorBrush)brush).Color;
                    return c.R + c.G + c.B < 3 * 128;
                }
                void Check(Window dialog,string mode,bool dark)
                {
                    Window.UpdateLayout();
                    dialog.UpdateLayout();
                    foreach (string name in new[] { "Light", "Dark", "System" })
                    {
                        var option = (RadioButton)dialog.FindName("Theme" + name);
                        if (option == null || !option.IsVisible || !option.IsEnabled || option.IsChecked != (name == mode))
                            throw new Exception("Unexpected appearance selection " + mode);
                    }
                    if (prefs.Theme != mode || Preferences.Load(config).Theme != mode || isDark != dark)
                        throw new Exception("Wrong active or saved theme " + mode);
                    if (pageGrid != grid || manualPage != 1 || tiles[0].Control != card ||
                        ((ImageBrush)tiles[0].Picture.Background).ImageSource != shot || ((Image)Avatar(0).Child).Source != icon)
                        throw new Exception("Appearance change replaced the page, card, screenshot or game icon");
                    var box = (Border)card.Template.FindName("CardBox",card);
                    var menu = card.ContextMenu;
                    var menuSurface = (Border)menu.Template.FindName("MenuSurface",menu);
                    if (Dark(Window.Background) != dark || Dark(dialog.Background) != dark ||
                        Dark(menuSurface.Background) != dark || Dark(box.Background) != dark ||
                        Dark(Txt("GameTitle").Foreground) == dark)
                        throw new Exception("Open windows and cards did not update together " + mode);
                }
                void OpenSettings(Action<Window> run)
                {
                    Window.Dispatcher.BeginInvoke(new Action(() => {
                        var dialog = Window.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                        try { run(dialog); }
                        finally { dialog.Close(); }
                    }),DispatcherPriority.ApplicationIdle);
                    Click(Btn("Settings"));
                }
                OpenSettings(dialog => {
                    Check(dialog,"Light",false);
                    ((RadioButton)dialog.FindName("ThemeDark")).IsChecked = true;
                    Check(dialog,"Dark",true);
                    RefreshTheme();
                    Check(dialog,"Dark",true);
                    Snap(dialog,"appearance");
                    ((RadioButton)dialog.FindName("ThemeSystem")).IsChecked = true;
                    Check(dialog,"System",false);
                    NotifyWindowsTheme(0x001A,true); // WM_SETTINGCHANGE
                    Check(dialog,"System",true);
                });
                CheckGrid(normal);
                Snap(Window,"dark");
                PreviewMenu(card.ContextMenu,"dark-menu");
                Capture("dark-compare",() => Click(tiles.Single(t => t.Slot.Id == "1-6").Control));
                Capture("dark-archive",() => ArchiveWindow(snapshots.List()).Show());
                Capture("dark-plan",() => Click(Btn("Sync")));
                Capture("dark-create",() => Click(Btn("Snapshot")));
                Capture("dark-route",RouteWindow(routeGame,"2-1").Show);
                Capture("dark-universal",UniversalWindow(generic,"2-1").Show);
                TestGuide("dark-");
                TestManualControls("dark-");
                Capture("dark-unlock",GalleryUnlockWindow(generic).Show);
                TestPicker("dark-");
                Capture("dark-occupied",OccupiedWindow(book.At(1,1),book.At(1,3)).Show);
                OpenSettings(dialog => {
                    Check(dialog,"System",true);
                    NotifyWindowsTheme(0x031A,false); // WM_THEMECHANGED
                    Check(dialog,"System",false);
                    ((RadioButton)dialog.FindName("ThemeLight")).IsChecked = true;
                    NotifyWindowsTheme(0x001A,true);
                    Check(dialog,"Light",false);
                });
                Console.WriteLine("Appearance modes, preference compatibility, live palette changes and image preservation passed.");
            }
            TestAppearance();
            CheckDirectoryControls(Snap);
            if (Get<Border>("LocationPanel").IsVisible) throw new Exception("Location details open by default");
            var firstCard = tiles[0].Control;
            Click(Btn("Locations"));
            Draw();
            if (!Get<Grid>("ABox").IsVisible || !Get<Grid>("BBox").IsVisible) throw new Exception("Hidden directories");
            Snap(Window,"locations");
            Click(Btn("Locations"));
            Draw();
            if (Get<Border>("LocationPanel").IsVisible || firstCard != tiles[0].Control)
                throw new Exception("Expanding locations reset the gallery");
            double initialWidth = Window.Width;
            double originalHeight = Window.Height;
            Window.Width = 1820;
            Window.Height = 1010;
            Draw();
            Snap(Window,"wide");
            Window.Width = initialWidth;
            Window.Height = originalHeight;
            Draw();
            var removed = new[] {a,b,a.Mirror}.SelectMany(shelf => shelf.Files
                .Where(kv => kv.Key == "1-2-LT1.save" || kv.Key == "1-6-LT1.save")
                .Select(kv => (Shelf:shelf,kv.Key,kv.Value))).ToArray();
            foreach (var entry in removed) entry.Shelf.Files.Remove(entry.Key);
            game.Count -= 2;
            Select(game);
            Draw();
            if (pageGrid.Children.Count != 6 || dropCells.Count != 2 || book.At(1,3)?.Id != "1-3")
                throw new Exception("Empty cells or shifted positions");
            Snap(Window,"holes");
            Press(tiles.Single(t => t.Slot.Id == "1-1").Control);
            MoveOver(dropCells.Single(x => x.Value == 2).Key);
            EndFrame();
            Snap(Window,"drag");
            CancelSlotDrag();
            var choice = SlotWindow(book.At(1,1),SlotAction.Copy,null,(1,2));
            Capture("drop",choice.Show);
            Press(tiles.Single(t => t.Slot.Id == "1-1").Control);
            MoveOver(tiles.Single(t => t.Slot.Id == "1-3").Control);
            EndFrame();
            Snap(Window,"hover");
            CancelSlotDrag();
            var occupied = OccupiedWindow(book.At(1,1),book.At(1,3));
            Capture("occupied",occupied.Show);
            var both = OccupiedWindow(book.At(1,1),book.At(1,4));
            var actions = ((Grid)both.List.Children[3]).Children.Cast<Button>().ToArray();
            if (actions.Any(c => c.IsEnabled)) throw new Exception("Do not auto-resolve occupied conflict");
            var targetColumn = (StackPanel)((Border)((Grid)both.List.Children[0]).Children[2]).Child;
            targetColumn.Children.OfType<ComboBox>().Single().SelectedIndex = 1;
            if (!actions.All(c => c.IsEnabled)) throw new Exception("Choosing occupied version");
            Capture("occupied-conflict",both.Show);
            var contested = SlotWindow(book.At(1,4),SlotAction.Copy,null,(1,2));
            if (((Button)contested.Actions.Children[1]).IsEnabled) throw new Exception("Dragged conflict requires source choice");
            contested.Close();
            var blocked = SlotWindow(book.At(1,1),SlotAction.Move,null,(1,3));
            if (((Button)blocked.Actions.Children[1]).IsEnabled) throw new Exception("Must reject occupied destination");
            blocked.Close();
            TurnPage(2);
            Draw();
            if (pageGrid.Children.Count != 6 || dropCells.Count != 6 ||
                Get<StackPanel>("NoSlots").Visibility == Visibility.Visible) throw new Exception("Empty page");
            TurnPage(1);
            foreach (var entry in removed) entry.Shelf.Files.Add(entry.Key,entry.Value);
            game.Count += 2;
            Select(game);
            Draw();
            var firstPageSource = tiles.Single(t => t.Slot.Id == "1-1");
            var extra = new Slot { Name = "2-3-LT1.save", A = book.At(1,3).A };
            slots.Add(extra);
            book = ManualPages.Build(slots,a,b);
            Press(firstPageSource.Control);
            MoveOver(pageLinks.First(kv => kv.Value == 2).Key);
            Pump(() => manualPage == 2);
            EndFrame();
            var newTarget = tiles.Single(t => t.Slot == extra).Control;
            MoveOver(newTarget);
            if (slotDrag.Occupied != newTarget || slotDrag.Slot != firstPageSource.Slot)
                throw new Exception("Cross-page occupied hit and source identity");
            CancelSlotDrag();
            manualPage = 1;
            Select(game);
            Draw();
            var initialHeight = Window.Height;
            Window.Height = 1063;
            Draw();
            EndFrame();
            Snap(Window,"grouped");
            Window.Height = initialHeight;
            Draw();
            void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Get<ScrollViewer>("Scroll").ScrollToVerticalOffset(288);
            EndFrame();
            Snap(Window,"sections");
            sort = SlotSort.Newest;
            DrawCards();
            CheckGrid("1-6,1-5,1-4,1-3,1-2,1-1,auto-1,auto-2,auto-3,auto-4,quick-1,quick-2");
            sort = SlotSort.Oldest;
            DrawCards();
            CheckGrid("1-1,1-2,1-3,1-4,1-5,1-6,auto-4,auto-3,auto-2,auto-1,quick-2,quick-1");
            sort = SlotSort.Number;
            category = 1;
            DrawCards();
            CheckGrid("1-1,1-2,1-3,1-4,1-5,1-6");
            var tabsPanel = Get<StackPanel>("Tabs");
            if (((TextBlock)((Button)tabsPanel.Children[0]).Content).Text != "全部  6") throw new Exception("Tab counts");
            Click((Button)tabsPanel.Children[2]);
            CheckGrid("1-1");
            category = 2;
            DrawCards();
            CheckGrid("auto-1,auto-2,auto-3,auto-4");
            Click((Button)tabsPanel.Children[1]);
            CheckGrid("");
            Draw();
            CheckHit(Btn("ResetFilter"));
            Click(Btn("ResetFilter"));
            if (category != 0 || tab != 0) throw new Exception("Filter reset");
            Draw();
            CheckGrid(normal);
            Console.WriteLine("Numbered sections, separate time sorts, combined filters and sidebar artwork passed.");
            var conflict = slots.Single(s => s.Id == "1-6");
            Capture("compare",() => Click(tiles.Single(t => t.Slot == conflict).Control));
            Capture("launch",() => Click(Btn("Versions")));
            var same = slots.First(s => s.State == Status.Equal && s.Category == "手动");
            Capture("delete",() => OpenSlotEditor(same,SlotAction.Delete));
            Capture("reassign",() => OpenSlotEditor(same,SlotAction.Copy));
            Capture("conflict",() => OpenSlotEditor(conflict,SlotAction.Copy));
            var reorder = SlotWindow(same,SlotAction.Move,null);
            if (!((Button)reorder.Actions.Children[1]).IsEnabled) throw new Exception("Move into empty slot");
            reorder.Close();
            var chooseSource = SlotWindow(conflict,SlotAction.Copy,null);
            if (((Button)chooseSource.Actions.Children[1]).IsEnabled) throw new Exception("Must choose a conflicting source");
            chooseSource.Close();
            Capture("plan",() => Click(Btn("Sync")));
            Capture("settings",() => Click(Btn("Settings")));
            Capture("choose",() => Pick(false));
            Capture("history",() => Click(Btn("History")));
            Capture("create",() => Click(Btn("Snapshot")));
            Capture("archive-empty",() => ArchiveWindow(snapshots.List()).Show());
            void AddTestRecord(string label, SaveEntry slot = null)
            {
                Window.Dispatcher.BeginInvoke(new Action(() => {
                    var win = Window.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                    var outer = (DockPanel)win.Content;
                    var field = (TextBox)((StackPanel)((ScrollViewer)outer.Children[2]).Content).Children[1];
                    field.Text = label;
                    var buttons = (StackPanel)((DockPanel)outer.Children[1]).Children[0];
                    Click((Button)buttons.Children[1]);
                }),DispatcherPriority.ApplicationIdle);
                CreateSnapshot(slot);
                Pump(() => !writing);
            }
            AddTestRecord("更新至 1.3 前");
            AddTestRecord("初次登上观景台",conflict.B);
            AddTestRecord("第二条路线 · 湖边",slots.Single(s => s.Id == "auto-1").A);
            Get<Border>("Toast").Visibility = Visibility.Collapsed;
            CheckArchiveManagement(conflict,Hide,Click,Pump,EndFrame,Snap);
            var items = snapshots.List();
            if (items.Count != 3 || items.Any(i => i.Problem != null)) throw new Exception("Create snapshots");
            var archive = ArchiveWindow(items);
            Window.Dispatcher.BeginInvoke(new Action(() => {
                EndFrame();
                Snap(archive.Win,"archive");
                var tools = (DockPanel)archive.Header.Children[2];
                var field = (TextBox)((Grid)tools.Children[0]).Children[0];
                field.Text = "观景台";
                if (archive.List.Children.Cast<FrameworkElement>().Count(el => el.Visibility == Visibility.Visible) != 1)
                    throw new Exception("Archive search");
                field.Clear();
                var tabs = (StackPanel)tools.Children[1];
                Click((Button)tabs.Children[2]);
                if (archive.List.Children.Cast<FrameworkElement>().Count(el => el.Visibility == Visibility.Visible) != 1)
                    throw new Exception("Archive filter");
                var row = (DockPanel)archive.List.Children.OfType<Border>().Single(r => r.IsVisible).Child;
                var view = (Button)((StackPanel)row.Children[1]).Children[0];
                var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                var timeout = DateTime.UtcNow.AddSeconds(8);
                poll.Tick += (_,__) => {
                    if (DateTime.UtcNow > timeout) throw new Exception("Restore target chooser timed out");
                    var win = archive.Win.OwnedWindows.Cast<Window>().FirstOrDefault(w => w.IsVisible);
                    if (win == null) return;
                    poll.Stop();
                    EndFrame();
                    var outer = (DockPanel)win.Content;
                    var target = (ComboBox)((StackPanel)outer.Children[0]).Children[2];
                    var choose = (Button)((StackPanel)((DockPanel)outer.Children[1]).Children[0]).Children[1];
                    if (choose.IsEnabled) throw new Exception("Automatic restore target");
                    target.SelectedItem = target.Items.OfType<ComboBoxItem>().Single(x => x.Tag == b);
                    if (!choose.IsEnabled) throw new Exception("Missing restore target");
                    Snap(win,"contents");
                    Capture("restoreplan", () => Click(choose));
                };
                poll.Start();
                Click(view);
            }),DispatcherPriority.ApplicationIdle);
            archive.Show();
            var plan = PlanWindow();
            var bulk = (WrapPanel)plan.Header.Children[3];
            var confirm = (Button)plan.Actions.Children[1];
            if (!confirm.Content.ToString().Contains("4 项")) throw new Exception("Default missing-only plan");
            Click((Button)bulk.Children[1]);
            if (!confirm.Content.ToString().Contains("6 项")) throw new Exception("Prefer recent plan");
            Click((Button)bulk.Children[2]);
            if (!confirm.Content.ToString().Contains("4 项")) throw new Exception("One-way plan");
            var manual = bulk.Children.OfType<CheckBox>().Single();
            manual.IsChecked = true;
            Click((Button)bulk.Children[1]);
            int expected = slots.Count(s => s.CanCopy && s.Category == "手动");
            if (!confirm.Content.ToString().Contains(expected + " 项")) throw new Exception("Manual filter bypass");
            Click((Button)bulk.Children[4]);
            if (confirm.IsEnabled) throw new Exception("Skip all");
            plan.Close();
            var copies = slots.Where(s => s.CanCopy).Select(s => s.Plan(s.Choose(Mode.Newest),a,b)).ToList();
            var record = sync.Apply(copies,"模拟同步");
            Capture("restore",() => Click(Btn("History")));
            sync.Undo(record.Id);
            var original = slots;
            sort = SlotSort.Continuous;
            slots = Enumerable.Range(0,12).SelectMany(_ => original).ToList();
            DrawCards();
            Draw();
            var scroll = Get<ScrollViewer>("Scroll");
            scroll.ScrollToEnd();
            Pump(() => tiles.Last().Picture.Child == null && !tiles.First().Loading);
            if (cached.Count > 42) throw new Exception("Too many thumbnails retained");
            scroll.ScrollToTop();
            Pump(() => tiles.First().Picture.Child == null && !tiles.Last().Loading);
            slots = original;
            sort = SlotSort.Number;
            DrawCards();
            Window.Width = 948;
            Window.Height = 640;
            Draw();
            Snap(Window,"compact");
            Window.Width = 880;
            Window.Height = 460;
            string shortName = game.Name;
            var longEntry = book.At(1,1).Best;
            string oldVersion = longEntry.GameVersion;
            string oldTitle = longEntry.SaveName;
            longEntry.GameVersion = "Chapter_12_Extended_Edition";
            longEntry.SaveName = "一直往前走，直到河岸边的最后一盏灯熄灭";
            game.Name = "云海来信  ·  收藏版第十二章  A Letter Across the Sea of Clouds";
            Select(game);
            Click(Btn("Locations"));
            Draw();
            Snap(Window,"long");
            if (!Txt("GameTitle").ToolTip.ToString().Contains(game.Name) ||
                !tiles[0].Control.ToolTip.ToString().Contains("Chapter 12 Extended Edition"))
                throw new Exception("Missing full name or version");
            foreach (string id in new[] { "Launch", "Versions", "Snapshot", "Sync", "Refresh", "Locations", "Type", "Sort", "Add", "Settings" })
                CheckHit(Btn(id));
            CheckHit(tiles[0].Control);
            Click(Btn("Locations"));
            game.Name = shortName;
            longEntry.GameVersion = oldVersion;
            longEntry.SaveName = oldTitle;
            Select(game);
            TurnPage(12345);
            Draw();
            foreach (var button in pageLinks.Keys) CheckHit(button);
            if (Get<ScrollViewer>("GameList").ActualHeight < 75 || pageGrid.Columns != 3 ||
                pageLinks.Keys.Any(k => !k.IsVisible || k.ActualWidth < 24))
                throw new Exception("Compact layout hides navigation");
            Snap(Window,"small");
            TurnPage(1);
            Window.Width = 948;
            Window.Height = 640;
            Select(games[2]);
            Draw();
            Snap(Window,"single");
            if (b != null || tiles.Count == 0) throw new Exception("Single-directory view");
            Select(games[0]);
            var first = a;
            var other = games[1].Second;
            StorePair(game, first, other);
            Select(game);
            if (b != other || !Get<Border>("LocationPanel").IsVisible) throw new Exception("Version selection");
            prefs.Pairs[game.Key][1] += "_offline";
            Select(game);
            if (b != null || Get<Border>("LocationPanel").IsVisible) throw new Exception("Offline directory fallback");
            prefs.Pairs.Clear();
            Select(game);
            tab = 1;
            DrawCards();
            if (tiles.Count != 6) throw new Exception("Filter differences");
            Get<TextBox>("Search").Text = games[1].Name;
            if (Get<StackPanel>("Games").Children.Count != 1 || !(Avatar(0).Child is Image)) throw new Exception("Search / cached icon");
            Click(Btn("ClearSearch"));
            if (Get<TextBox>("Search").Text.Length > 0 || Btn("ClearSearch").IsVisible ||
                Get<StackPanel>("Games").Children.Count != games.Count) throw new Exception("Search did not reset");
            CheckLibraryFilters(CheckHit,Snap);
            File.Copy(typeof(UITests).Assembly.Location,installation.Launchers[1]);
            prefs.Launchers[games[0].Key] = installation.Launchers[1];
            gameIcons.Remove(games[0]);
            DrawGames();
            Pump(() => Avatar(0).Child is Image);
            if (!(((Image)Avatar(0).Child).Source is BitmapSource loaded) || loaded is BitmapImage)
                throw new Exception("Preferred version's embedded icon not used");
            // Simulate a 2.3 library whose old launch choice and directory pair belong to different seasons.
            var appStore = games[0].First;
            var main = games[0].Second;
            string local = Path.Combine(tempRoot,"CloudLetters-S1-pc");
            var empty = new Shelf { Key=main.Key, Where=new Location {
                GameRoot=local, GameTitle="云海来信", Path=Path.Combine(local,"game","saves"),
                Launchers=new[] { Path.Combine(local,"CloudLetters.exe") } } };
            main.Where.GameTitle = "云海来信 Season 2";
            prefs.Pairs[main.Key] = new[]{ appStore.Path, empty.Path };
            var grouped = new Game { Key=main.Key, Name=main.Title, Shelves=new(){appStore,main,empty} };
            games = SeasonViews.Expand(new[] { grouped });
            var s1 = games.Single(g=>g.Season == 1);
            var s2 = games.Single(g=>g.Season == 2);
            if (SeasonViews.Restore(games,main.Key,prefs)!=s2 || AllShelves.Count()!=3)
                throw new Exception("Legacy preference or duplicate shared store");
            Get<Border>("Toast").Visibility = Visibility.Collapsed;
            ChooseGame(s1);
            Draw();
            if (SeasonViews.Restore(games,main.Key,prefs)!=s1)
                throw new Exception("Background scan displaced selected season");
            if (a!=empty || b!=null || slots.Count!=0 || CurrentLauncher()?.Root!=local ||
                Txt("LaunchLabel").Text!="启动游戏" || LaunchChoices().Count!=1 || prefs.Selected!=s1.PreferenceKey)
                throw new Exception("Empty first season inherited the second season's settings");
            Snap(Window,"season1");
            Get<TextBox>("Search").Text="第二季";
            if (firstResult!=s2 || Get<StackPanel>("Games").Children.Count!=1) throw new Exception("Season search");
            ChooseGame(firstResult);
            Get<TextBox>("Search").Clear();
            Draw();
            if (a!=main || b!=null || CurrentLauncher()?.Exe!=installation.Launchers[1] || slots.Count!=main.Files.Count)
                throw new Exception("Season 2 launcher or saves");
            Snap(Window,"season2");
            StorePair(s2,main,appStore);
            ChooseGame(s1);
            StorePair(s1,appStore,main);
            if (prefs.Pairs.ContainsKey(s1.PreferenceKey) || CurrentLauncher()?.Root!=local || b!=null)
                throw new Exception("An unrelated comparison displaced the active season");
            ChooseGame(s2);
            games=SeasonViews.Expand(new[]{grouped});
            Select(SeasonViews.Restore(games,prefs.Selected,prefs));
            if (a!=main || b!=appStore || game.Season!=2 || CurrentLauncher()?.Root!=main.Where.GameRoot)
                throw new Exception("Season selection and pairing lost on refresh");
            Console.WriteLine("Separate season rows, launcher, search, manual comparison and refresh passed.");
            games.Clear();
            Select(null);
            Window.UpdateLayout();
            CheckHit(Btn("AddEmpty"));
            Snap(Window,"welcome");
            Window.Close();
        }
    }
}
