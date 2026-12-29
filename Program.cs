using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace SaveManager
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            try
            {
                PdfResources.Register();
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var ui = new Manager(AppDomain.CurrentDomain.BaseDirectory);
                app.Run(ui.Window);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.GetBaseException().Message, "游戏库未能正常运行", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    partial class Manager
    {
        public readonly Window Window = (Window)XamlReader.Parse(Layout.Main);
        readonly string data, config, appRoot, backupRoot;
        readonly Func<IEnumerable<string>> defaultRoots;
        readonly SyncEngine sync;
        readonly SnapshotStore snapshots;
        readonly string snapshotRoot;
        readonly Preferences prefs;
        readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        List<Game> games = new List<Game>();
        Game game;
        Shelf a, b;
        List<Slot> slots = new List<Slot>();
        int tab, category;
        SlotSort sort;
        CancellationTokenSource scanning;
        bool writing, hotkey, showLocationDetails;
        IntPtr hwnd;
        const int HotkeyId = 6241;
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        T Get<T>(string name) where T : class => (T)Window.FindName(name);
        Button Btn(string name) => Get<Button>(name);
        TextBlock Txt(string name) => Get<TextBlock>(name);
        static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

        public Manager(string home, bool launch = true)
        {
            string workspace = Path.GetDirectoryName(home.TrimEnd('\\'));
            defaultRoots = () => Discovery.DefaultRoots(workspace);
            data = Path.Combine(home, "Data");
            config = Path.Combine(data, "settings.json");
            backupRoot = Path.Combine(data, "Backups");
            snapshotRoot = Path.Combine(data,"Snapshots");
            snapshots = new SnapshotStore(snapshotRoot);
            appRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RenPy");
            sync = new SyncEngine(backupRoot);
            prefs = Preferences.Load(config);
            InitializeTheme();
            // Tooltips are hosted in their own popup, outside the main window's visual tree.
            Application.Current.Resources[typeof(ToolTip)] = Window.Resources[typeof(ToolTip)];
            WireSlotDrag();
            if (launch)
            {
                _ = Task.Run(RouteWorkspace.Recover);
                Window.MinWidth = Math.Min(Window.MinWidth, SystemParameters.WorkArea.Width - 20);
                Window.MinHeight = Math.Min(Window.MinHeight, SystemParameters.WorkArea.Height - 20);
                Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width - 20);
                Window.Height = Math.Min(Window.Height, SystemParameters.WorkArea.Height - 20);
                Window.SourceInitialized += (_, __) => {
                    hwnd = new WindowInteropHelper(Window).Handle;
                    HwndSource.FromHwnd(hwnd).AddHook(HotkeyHook);
                    if (prefs.Hotkey) SetHotkey(true);
                };
                Window.Loaded += async (_, __) => {
                    await Scan();
                    if (prefs.LoadFailed) Toast("旧设置未能读取，保存新设置前将保留原文件。");
                    if (prefs.SearchDrives && Window.IsVisible) await SearchGames();
                };
            }
            Window.Closing += (_, e) => {
                if (writing) { e.Cancel = true; return; }
                scanning?.Cancel();
                exploring?.Cancel();
                if (hotkey) UnregisterHotKey(hwnd, HotkeyId);
            };
            Window.KeyDown += async (_, e) => {
                if (e.Key == Key.F5) await Scan();
                if (e.Key == Key.Escape) { scanning?.Cancel(); exploring?.Cancel(); }
            };
            var search = Get<TextBox>("Search");
            Window.PreviewKeyDown += (_,e) => {
                if (writing || scanning != null || slotDrag != null) return;
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    search.Focus();
                    search.SelectAll();
                    e.Handled = true;
                }
                else if (search.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None && search.Text.Length > 0)
                {
                    if (e.Key == Key.Escape) { search.Clear(); e.Handled = true; }
                    if (e.Key == Key.Enter && search.Text.Trim().Length > 0)
                    {
                        e.Handled = true;
                        if (firstResult != null) ChooseGame(firstResult);
                    }
                }
            };
            Window.AllowDrop = true;
            Window.DragOver += (_, e) => {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Window.Drop += async (_, e) => {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && scanning == null && !writing)
                    await AddPaths(paths.Select(p => File.Exists(p) ? Path.GetDirectoryName(p) : p));
            };
            toastTimer.Tick += (_, __) => {
                Get<Border>("Toast").Visibility = Visibility.Collapsed;
                toastTimer.Stop();
            };
            search.TextChanged += (_, __) => {
                DrawGames();
                Get<ScrollViewer>("GameList").ScrollToTop();
                if (search.Text.Trim().Length == 0 && game != null)
                {
                    int index = games.IndexOf(game);
                    if (index >= 0 && Get<StackPanel>("Games").Children[index] is FrameworkElement row)
                        Window.Dispatcher.BeginInvoke(new Action(() => { if (row.IsVisible) row.BringIntoView(); }), DispatcherPriority.Loaded);
                }
            };
            foreach (var id in new[] { "ClearSearch", "ResetSearch" })
                Btn(id).Click += (_, __) => { search.Clear(); search.Focus(); };
            Btn("ViewResult").Click += (_, __) => ChooseGame(firstResult);
            Btn("AddSearch").Click += async (_, __) => await Browse();
            Btn("Locations").Click += (_, __) => {
                showLocationDetails = !Get<Border>("LocationPanel").IsVisible;
                ShowLocations(showLocationDetails);
            };
            Btn("CheckLocations").Click += (_, __) => {
                if (game?.Season > 0 && b == null) { Pick(false); return; }
                showLocationDetails = true;
                ShowLocations(true);
            };
            foreach (var id in new[] { "ResetFilter", "ClearFilters" })
                Btn(id).Click += (_, __) => { tab = category = 0; DrawCards(); };
            Btn("Refresh").Click += async (_, __) => await Scan();
            Btn("ScanGames").Click += async (_, __) => {
                if (exploring != null) exploring.Cancel();
                else await Scan(true);
            };
            Btn("Launch").Click += (_, __) => LaunchCurrent();
            Btn("Routes").Click += (_, __) => OpenRoutes();
            Btn("UnlockGallery").Click += (_, __) => OpenGalleryUnlock();
            Btn("Versions").Click += (_, __) => ChooseLaunch();
            Window.SizeChanged += (_,__) => FitWindow();
            Btn("CancelScan").Click += (_, __) => scanning?.Cancel();
            Btn("Add").Click += async (_, __) => await Browse();
            Btn("AddEmpty").Click += async (_, __) => await Browse();
            Btn("Settings").Click += (_, __) => Settings();
            Btn("Archive").Click += (_, __) => Archive();
            Btn("Snapshot").Click += (_, __) => CreateSnapshot();
            Btn("History").Click += (_, __) => History();
            Btn("Sync").Click += (_, __) => { if (b == null) Pick(false); else Plan(); };
            Btn("Type").Click += (_, __) => Menu(Btn("Type"), Categories, category, i => { category = i; DrawCards(); });
            Btn("Sort").Click += (_, __) => Menu(Btn("Sort"), Sorts, (int)sort, i => { sort = (SlotSort)i; DrawCards(); });
            Get<StackPanel>("Cards").SizeChanged += (_, e) => { if (e.WidthChanged) ResizeCards(); };
            Get<ScrollViewer>("Scroll").ScrollChanged += (_, __) => LoadVisible();
        }

        void FitWindow()
        {
            bool wide = Window.ActualWidth >= 1080;
            bool small = Window.ActualWidth < 970;
            bool low = Window.ActualHeight < 615;
            Txt("SnapshotLabel").Visibility = Show(wide);
            Txt("SnapshotGlyph").Margin = new Thickness(0,0,wide ? 9 : 0,0);
            Txt("SyncLabel").Visibility = Show(!small);
            Txt("SyncGlyph").Margin = new Thickness(0,0,small ? 0 : 9,0);
            Get<Grid>("Body").ColumnDefinitions[0].Width = new GridLength(small ? 204 : 234);
            FitFilterBar();
            Get<StackPanel>("Brand").Margin = low ? new Thickness(9,11,0,10) : new Thickness(9,24,0,24);
            Get<DockPanel>("LibraryHeading").Margin = low ? new Thickness(10,6,4,3) : new Thickness(10,17,4,8);
            Get<DockPanel>("GameHeader").Margin = low ? new Thickness(0,7,0,3) : new Thickness(0,19,0,11);
            Txt("GameTitle").FontSize = low || small ? 21 : 25;
            var nav = Get<StackPanel>("Navigation");
            nav.Margin = low ? new Thickness(0,4,0,4) : new Thickness(0,10,0,12);
            foreach (var item in nav.Children.OfType<Button>())
                item.Padding = new Thickness(12,low ? 5 : 10,12,low ? 5 : 10);
        }

        void ShowLocations(bool open)
        {
            Get<Border>("LocationPanel").Visibility = Show(open);
            Btn("CheckLocations").Visibility = Show(!open && slots.Count == 0);
            Btn("CheckLocations").Content = game?.Season > 0 && b == null ? "选择对照目录" : "查看存档位置";
            Txt("LocationArrow").Text = open ? "\uE70E" : "\uE70D";
            Btn("Locations").Background = open ? Paint(Lilac) : Brushes.Transparent;
        }

        IntPtr HotkeyHook(IntPtr h, int msg, IntPtr id, IntPtr l, ref bool handled)
        {
            if (msg == 0x312 && id.ToInt32() == HotkeyId)
            {
                handled = true;
                Window.Dispatcher.BeginInvoke(new Action(async () => {
                    if (!Window.IsEnabled || Window.OwnedWindows.Cast<Window>().Any(w => w.IsVisible)) return;
                    if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
                    Window.Activate();
                    await Scan();
                }));
            }
            return IntPtr.Zero;
        }

        void SetHotkey(bool on)
        {
            if (on && !hotkey)
            {
                hotkey = RegisterHotKey(hwnd, HotkeyId, 0x4003, 0x78);
                if (!hotkey) Toast("Ctrl + Alt + F9 已被占用，未开启快捷键。");
            }
            if (!on && hotkey) { UnregisterHotKey(hwnd, HotkeyId); hotkey = false; }
            prefs.Hotkey = hotkey;
        }

        void Remember()
        {
            try { prefs.Save(config); }
            catch (Exception ex) { Toast("无法保存设置，下次启动将使用原设置。" + ex.Message); }
        }

        void Toast(string message)
        {
            Txt("Notice").Text = message;
            Get<Border>("Toast").Visibility = Visibility.Visible;
            toastTimer.Stop();
            toastTimer.Start();
        }

        void Error(Exception e) => MessageBox.Show(Window, e.Message, "操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning);

        void Busy(string title, bool cancel = false)
        {
            Get<Grid>("Body").IsEnabled = title == null;
            Get<Border>("Busy").Visibility = Show(title != null);
            Txt("BusyTitle").Text = title;
            Txt("BusyDetail").Text = cancel ? "正在检查本地目录…" : "正在核对文件并保护原有进度…";
            Btn("CancelScan").Visibility = Show(cancel);
        }

        async Task Scan(bool all = false, string added = null, bool? selectA = null)
        {
            if (scanning != null || writing) return;
            CancelSlotDrag();
            if (all) exploring?.Cancel();
            scanning = new CancellationTokenSource();
            Busy(all ? "扫描本地磁盘" : "正在整理存档", true);
            try
            {
                var token = scanning.Token;
                string key = game?.PreferenceKey ?? prefs.Selected;
                var extra = prefs.Roots.Concat(discovered).Distinct(Library.IgnoreCase).ToArray();
                void Progress(string p) => Window.Dispatcher.BeginInvoke(new Action(() => {
                    if (!token.IsCancellationRequested && scanning != null) Txt("BusyDetail").Text = p;
                }));
                var result = await Task.Run(() => {
                    var roots = defaultRoots().Concat(extra);
                    var locations = Discovery.Find(appRoot, roots, all, token, Progress, extra);
                    return SeasonViews.Expand(Library.Read(locations, appRoot, token, Progress));
                }, token);
                token.ThrowIfCancellationRequested();
                games = result;
                gameIcons.Clear();
                if (all)
                {
                    foreach (var s in AllShelves.Where(x => x.Where.GameRoot != null || x.Where.IsPortable))
                        AddRoot(s.Where.IsPortable ? s.Path : s.Where.GameRoot);
                    Remember();
                    Toast(ScanSummary());
                }
                var next = SeasonViews.Restore(games, key, prefs);
                if (added != null)
                {
                    string prefix = added.TrimEnd('\\') + "\\";
                    var found = AllShelves.Where(s => Library.IgnoreCase.Equals(s.Path, added) ||
                        s.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (found.Count == 0) Toast("此目录下未发现 Ren’Py 游戏或存档。可选择游戏根目录或含 .save 的文件夹。");
                    else if (selectA != null && next != null && found.Count == 1)
                    {
                        StorePair(next, selectA.Value ? found[0] : a, selectA.Value ? b ?? a : found[0]);
                    }
                    else if (selectA == null)
                    {
                        next = games.First(g => g.Shelves.Contains(found[0]));
                        if (found.Count == 1 && next.Shelves.Count > 1 && found[0] != next.First)
                            StorePair(next, next.First, found[0]);
                    }
                    else Toast("已添加多个位置，请再选择要对照的目录。");
                }
                Select(next ?? games.FirstOrDefault(g => g.Differences > 0) ?? games.FirstOrDefault());
                if (added != null && game != null) { prefs.Selected = game.PreferenceKey; Remember(); }
            }
            catch (OperationCanceledException) { Toast("已取消扫描，保留上次结果。"); }
            catch (Exception e) { Error(e); }
            finally
            {
                scanning.Dispose();
                scanning = null;
                Busy(null);
                if (game == null) Select(null);
            }
        }

        IEnumerable<Shelf> AllShelves => games.SelectMany(g => g.Shelves).Distinct();
        IEnumerable<Shelf> ComparableShelves => AllShelves.SelectMany(s => s.Mirror == null ?
            new[]{s} : new[]{s,s.Mirror});
        void AddRoot(string path)
        {
            if (Directory.Exists(path) && !prefs.Roots.Contains(path, Library.IgnoreCase)) prefs.Roots.Add(path);
        }

        async Task AddPaths(IEnumerable<string> paths, bool? selectA = null)
        {
            var dirs = paths.Where(Directory.Exists).Distinct(Library.IgnoreCase).ToList();
            if (dirs.Count == 0) return;
            foreach (var path in dirs) AddRoot(path);
            Remember();
            Get<TextBox>("Search").Clear();
            await Scan(false, dirs.First(), selectA);
        }

        async Task Browse(bool? selectA = null)
        {
            try
            {
                var folder = FolderPicker.Open(hwnd);
                if (folder != null) await AddPaths(new [] {folder}, selectA);
            }
            catch (Exception ex) { Error(ex); }
        }

        void StorePair(Game owner, Shelf left, Shelf right)
        {
            if (left == null || right == null || Library.IgnoreCase.Equals(left.Path, right.Path))
            {
                Toast("请选择两个不同的存档位置。");
                return;
            }
            if (!owner.Owns(left) && !owner.Owns(right))
            {
                Toast(owner.Season > 0 ? "请保留本季的游戏目录，再选择另一处存档。" :
                    "请保留当前游戏的一个位置，或先从左侧选择目标游戏。");
                return;
            }
            prefs.Pairs[owner.PreferenceKey] = new[] { left.Path, right.Path };
            Remember();
        }

        void Select(Game value)
        {
            bool refreshed = game != null && value != game && Library.IgnoreCase.Equals(game.PreferenceKey,value?.PreferenceKey);
            string[] previous = refreshed && a != null && b != null ? new[] { a.Path, b.Path } : null;
            CancelSlotDrag();
            if (game?.PreferenceKey != value?.PreferenceKey) { tab = 0; category = 0; manualPage = 1; }
            game = value;
            if (game == null) { DrawGames(); return; }
            a = game.First;
            b = game.Second;
            if (!prefs.Pairs.TryGetValue(game.PreferenceKey, out var pair)) pair = previous;
            if (pair?.Length == 2)
            {
                var x = ComparableShelves.FirstOrDefault(s => Library.IgnoreCase.Equals(s.Path, pair[0]));
                var y = ComparableShelves.FirstOrDefault(s => Library.IgnoreCase.Equals(s.Path, pair[1]));
                if (x != null && y != null && x != y && (game.Owns(x) || game.Owns(y))) { a = x; b = y; }
                else
                {
                    b = null;
                    Toast("之前选定的目录不可用，已暂停配对。请重新选择目录 B。");
                }
            }
            slots = Library.Compare(a,b);
            book = ManualPages.Build(slots,a,b);
            DrawGames();
            if (b == null) tab = 0;
            ShowLauncher();
            Txt("GameTitle").Text = game.Name;
            Txt("GameTitle").ToolTip = game.Name + "\n" + game.Key;
            bool extra = SlotEditor.Mirrors(a,b).Any(m => m.Files.Any(f =>
                !new[] {a,b}.Any(s => s != null && s.Files.TryGetValue(f.Key,out var other) &&
                    !string.IsNullOrEmpty(other.Hash) && Library.IgnoreCase.Equals(other.Hash,f.Value.Hash))));
            bool incomplete = a.Problem != null || b?.Problem != null;
            string warning = incomplete ? "读取不完整" : extra ? "sync 有独立进度" :
                b != null && a.Key != b.Key ? "跨目录对照" : null;
            if (game.Season > 0 && warning == null && b != null)
                warning = "跨季请核对";
            string recent = slots.Count > 0 ? "最近保存  " + Date(slots.Max(s => s.Best.Time)) : "暂无存档";
            Txt("LocationLabel").Text = b != null ? "存档位置" : game.Season > 0 ? "本季游戏目录" : "存档位置 · 单目录";
            Btn("Locations").Foreground = Paint(warning != null ? Warning : "Secondary");
            Btn("Locations").ToolTip = "查看或切换存档位置\nA  " + a.Caption + "\n" + a.Path +
                (b != null ? "\nB  " + b.Caption + "\n" + b.Path : "\nB  未选择对照目录");
            Txt("Subtitle").Text = (warning == null ? "" : warning + "   ·   ") + recent;
            Txt("Subtitle").ToolTip = Txt("Subtitle").Text + (extra ? "\n展开存档位置，点击目录 A 或 B，选择「引擎 sync」可对照额外进度。" : "");
            ShowLocations(showLocationDetails || incomplete || b != null && (a.Key != b.Key || game.Season > 0));
            DrawLocation("ABox", a, true);
            DrawLocation("BBox", b, false);
            Btn("Snapshot").IsEnabled = slots.Count > 0 && a.Problem == null && b?.Problem == null;
            Btn("Sync").IsEnabled = b == null || slots.Any(s => s.CanCopy);
            Txt("SyncLabel").Text = b == null ? "添加对照" : "同步存档";
            Txt("SyncGlyph").Text = b == null ? "\uE710" : "\uE895";
            ToolTipService.SetShowOnDisabled(Btn("Sync"),true);
            Btn("Sync").ToolTip = b == null ? "添加对照，选择第二个位置" : slots.Any(s => s.CanCopy) ?
                "同步存档，先查看清单再确认写入" : "没有可同步的差异";
            if (a.Problem != null || b?.Problem != null) Toast("目录读取不完整，已暂停同步。请检查访问权限后刷新。");
            DrawCards();
        }

        void Reveal(string path)
        {
            try
            {
                if (!Directory.Exists(path)) { Toast("此文件夹尚未创建。"); return; }
                Process.Start(new ProcessStartInfo("explorer.exe","\"" + path + "\"") { UseShellExecute = false });
            }
            catch (Exception ex) { Error(ex); }
        }
    }
}

