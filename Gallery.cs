using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace SaveManager
{
    partial class Manager
    {
        static readonly string[] Categories = new[] { "所有类型" }.Concat(Slot.Categories).ToArray();
        static readonly string[] Sorts = { "按页显示", "最新优先", "最早优先", "连续显示" };
        static string Date(SaveEntry e, bool full = false) => Date(e.Time,full);
        static string Date(DateTime time, bool full = false) =>
            time == DateTime.MinValue ? "时间未知" : time.ToString(full ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd HH:mm");
        static TextBlock Text(string value, double size = 14, string color = Ink, bool bold = false)
            => new TextBlock { Text = value, FontSize = size, Foreground = Paint(color),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        static TextBlock Icon(string code, string color = Muted, int size = 15)
        {
            var t = Text(code, size, color);
            t.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            return t;
        }
        static StackPanel Row(params UIElement[] children)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var el in children) row.Children.Add(el);
            return row;
        }
        static Border Box(UIElement child, string bg, double radius, Thickness padding = default) =>
            new Border { Child = child, Background = Paint(bg), CornerRadius = new CornerRadius(radius), Padding = padding };
        static T Space<T>(T el, double l = 0, double t = 0, double r = 0, double b = 0) where T : FrameworkElement
        {
            el.Margin = new Thickness(l,t,r,b);
            return el;
        }
        Button Button(object content, Action action, string style = null)
        {
            var button = new Button { Content = content };
            if (style != null) button.Style = (Style)Window.Resources[style];
            button.Click += (_, __) => action();
            return button;
        }

        void Menu(Button button, string[] options, int index, Action<int> use)
        {
            var menu = new ContextMenu { Style = (Style)Window.Resources["SelectionMenu"],
                PlacementTarget = button, MinWidth = 134, FontSize = 14,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            for (int i = 0; i < options.Length; i++)
            {
                int j = i;
                var item = new MenuItem { Header = options[j], IsChecked = index == j, Padding = new Thickness(8,6,12,6) };
                item.Click += (_, __) => use(j);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        // Each scan creates fresh Game instances. Searching, switching games and redrawing
        // the sidebar share pending reads, but a rescan rechecks any replaced executables.
        readonly Dictionary<Game,Task<BitmapSource>> gameIcons = new Dictionary<Game,Task<BitmapSource>>();
        readonly SemaphoreSlim iconReaders = new SemaphoreSlim(2);

        async Task<BitmapSource> ReadGameIcon(Game item)
        {
            string saved = SavedLauncher(item);
            var installs = item.Shelves.Where(s => s.Where.GameRoot != null && !s.IsSync && !s.IsSnapshot)
                .SelectMany(s => s.Where.Launchers.DefaultIfEmpty().Select(exe => (Exe: exe, Root: s.Where.GameRoot)))
                .OrderByDescending(x => x.Exe != null && Library.IgnoreCase.Equals(x.Exe,saved)).ToArray();
            if (installs.Length == 0) return null;
            await iconReaders.WaitAsync();
            try
            {
                if (!games.Contains(item)) return null;
                return await Task.Run(() => installs.Select(x => GameIcon.Read(x.Exe,x.Root)).FirstOrDefault(i => i != null));
            }
            finally { iconReaders.Release(); }
        }

        async Task ShowGameIcon(Game item, Border avatar)
        {
            if (!gameIcons.TryGetValue(item,out var load)) gameIcons[item] = load = ReadGameIcon(item);
            var image = await load;
            if (image == null) return;
            // Attach only to the exact row that requested the icon, never to a recycled index.
            var view = new Image { Source = image, Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(view,BitmapScalingMode.HighQuality);
            avatar.Background = Brushes.Transparent;
            avatar.Child = view;
        }

        Game firstResult;
        void ChooseGame(Game item)
        {
            if (item == null || !games.Contains(item) || writing || scanning != null) return;
            prefs.Selected = item.PreferenceKey;
            Remember();
            Select(item);
        }

        void DrawGames()
        {
            string input = Get<TextBox>("Search").Text;
            string search = input.Trim();
            Txt("Hint").Visibility = Txt("SearchKeys").Visibility = Show(input.Length == 0);
            Btn("ClearSearch").Visibility = Show(input.Length != 0);
            Txt("GameCount").ToolTip = $"共 {games.Count} 款游戏，其中 {games.Count(Launchable)} 款可启动";
            var panel = Get<StackPanel>("Games");
            panel.Children.Clear();
            firstResult = null;
            bool selectedVisible = false;
            foreach (var item in games)
            {
                string season = item.Season > 0 ? $" S{item.Season} Season {item.Season} 第{item.Season}季 " : "";
                if ((item.Name + season + " " + item.Key + " " + string.Join(" ", item.Shelves.Select(s => Library.Pretty(s.Title) + " " + s.Path)))
                    .IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                firstResult ??= item;
                bool active = item == game;
                selectedVisible |= active;
                string initials = string.Concat((item.SeriesTitle ?? item.Name).Split(' ').Where(t => t.Length > 0).Take(2).Select(t => t[0])).ToUpperInvariant();
                var label = Text(initials, 15, active ? Accent : "StatusText", true);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                var avatar = Space(Box(label, active ? Paper : "NeutralFill", 9), r:10);
                avatar.Width = avatar.Height = 36;
                avatar.VerticalAlignment = VerticalAlignment.Center;
                _ = ShowGameIcon(item,avatar);
                var tile = new DockPanel();
                tile.Children.Add(avatar);
                var words = new StackPanel();
                var line = new DockPanel();
                int differences = active ? slots.Count(s => s.Different) : item.Differences;
                if (differences > 0)
                {
                    var badge = Box(Text(differences.ToString(),11,Warning,true),WarningFill,8,new Thickness(6,1,6,1));
                    badge.ToolTip = differences + " 个槽位存在差异或异常";
                    DockPanel.SetDock(badge,Dock.Right);
                    line.Children.Add(badge);
                }
                string title = item.SeriesTitle ?? item.Name;
                line.Children.Add(Text(title,14, active ? Accent : Ink,true));
                words.Children.Add(line);
                string installed = Launchable(item) ? "可启动" : "仅存档";
                string info = item.Season > 0 ? $"{SeasonViews.Label(item.Season)} · {item.Count}档 · {installed}" :
                    $"{item.Count} 档  ·  {installed}";
                words.Children.Add(Space(Text(info,12, active ? "ActiveMuted" : Muted),t:4));
                tile.Children.Add(words);
                var control = Button(tile, () => ChooseGame(item), "Plain");
                control.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                control.ToolTip = item.Name + "\n" + item.Key + $"\n{item.Count} 个存档  ·  {installed}";
                control.Padding = new Thickness(10,11,8,11);
                if (active) control.Background = Paint(Lilac);
                panel.Children.Add(Space(control,b:4));
            }
            Txt("GameCount").Text = (search.Length == 0 ? "我的游戏" : "搜索结果") + "   " + panel.Children.Count;
            // A hidden selection must not leave launch and sync actions for
            // the wrong game visible. Keep the page and filters until chosen.
            bool searching = search.Length > 0 && games.Count > 0 && !selectedVisible;
            var details = Get<DockPanel>("GamePanel");
            Get<StackPanel>("SearchState").Visibility = Show(searching);
            Get<StackPanel>("Empty").Visibility = Show(!searching && game == null);
            details.Visibility = Show(!searching && game != null);
            if (searching)
            {
                bool found = firstResult != null;
                Txt("SearchTitle").Text = found ? $"找到 {panel.Children.Count} 款游戏" : "没有匹配的游戏";
                Txt("SearchHelp").Text = found ? "在左侧选择游戏，或按回车查看第一个结果。" : "试试更短的名称，或添加游戏所在的文件夹。";
                Btn("AddSearch").Visibility = Show(!found);
                Btn("ViewResult").Visibility = Show(found);
                Txt("ViewResultText").Text = found ? "查看  " + firstResult.Name : "";
                Btn("ViewResult").ToolTip = firstResult?.Name;
            }
        }

        static Border Tag(string id)
        {
            var t = Text(id, 14, id == "A" ? Accent : Teal, true);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            var box = Box(t, id == "A" ? Lilac : "TealFill", 8);
            box.Height = box.Width = 31;
            box.VerticalAlignment = VerticalAlignment.Center;
            return box;
        }

        void DrawLocation(string name, Shelf shelf, bool left)
        {
            var box = Get<Grid>(name);
            box.Children.Clear();
            var dock = new DockPanel();
            if (shelf != null)
            {
                var folder = Button(Icon("\uE8B7", Muted,16), () => Reveal(shelf.Path), "Plain");
                folder.ToolTip = "在资源管理器中打开\n" + shelf.Path;
                folder.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(folder, Dock.Right);
                dock.Children.Add(folder);
            }
            var tile = new DockPanel();
            tile.Children.Add(Space(Tag(left ? "A" : "B"),r:11));
            var stack = new StackPanel();
            var line = new DockPanel();
            var arrow = Space(Icon("\uE70D", Muted,11),8,0,0,0);
            DockPanel.SetDock(arrow,Dock.Right);
            line.Children.Add(arrow);
            if (shelf != null)
            {
                var count = Space(Text(shelf.Files.Count + " 份",12,Muted),l:6);
                DockPanel.SetDock(count,Dock.Right);
                line.Children.Add(count);
            }
            line.Children.Add(Text(shelf?.Caption ?? "选择对照目录",14,shelf == null ? Accent : Ink,true));
            stack.Children.Add(line);
            string path = shelf?.Path ?? "添加新版游戏或另一份存档";
            if (shelf != null && shelf.Where.IsAppData) path = @"%AppData%\RenPy\" + System.IO.Path.GetFileName(shelf.Path);
            var location = Text(path,12,Muted);
            if (shelf != null)
            {
                // Retain the identifying end of a long path as the window shrinks.
                string[] parts = path.Split('\\');
                location.SizeChanged += (_, e) => {
                    if (!e.WidthChanged || e.NewSize.Width <= 0) return;
                    var probe = Text(path,12,Muted);
                    probe.FontFamily = Window.FontFamily;
                    TextOptions.SetTextFormattingMode(probe,TextFormattingMode.Display);
                    int keep = Math.Min(parts.Length - 1,3);
                    while (keep > 0)
                    {
                        probe.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                        if (probe.DesiredSize.Width <= e.NewSize.Width) break;
                        probe.Text = @"…\" + string.Join(@"\",parts.Skip(parts.Length - keep));
                        keep--;
                    }
                    location.Text = probe.Text;
                };
            }
            stack.Children.Add(Space(location,t:4));
            tile.Children.Add(stack);
            var pick = Button(tile, () => Pick(left), "Plain");
            pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            pick.ToolTip = shelf == null ? "选择另一个游戏版本的存档位置" : shelf.Caption + "\n" + shelf.Path + "\n点击切换目录";
            dock.Children.Add(pick);
            box.Children.Add(dock);
        }

        static (string caption, string fg, string bg) StatusLook(Status state)
        {
            switch (state)
            {
                case Status.Equal: return ("已同步", Success, "SuccessFill");
                case Status.Conflict: return ("有冲突", Warning, WarningFill);
                case Status.OnlyA: return ("仅 A", Accent, Lilac);
                case Status.OnlyB: return ("仅 B", Teal, "TealFill");
                case Status.Broken: return ("读取异常", Danger, "DangerFill");
                default: return ("单目录", "StatusText", "NeutralFill");
            }
        }

        static Border Badge(Status state)
        {
            var look = StatusLook(state);
            var dot = Space(new Ellipse { Fill = Paint(look.fg), Width = 5, Height = 5 },r:5);
            var badge = Box(Row(dot,Text(look.caption,12,look.fg,true)),look.bg,6,new Thickness(7,3,7,3));
            badge.VerticalAlignment = VerticalAlignment.Center;
            return badge;
        }

        sealed class Tile
        {
            public Slot Slot;
            public Button Control;
            public Border Picture;
            public bool Loading;
            public int Request;
        }
        readonly List<Tile> tiles = new List<Tile>();
        readonly HashSet<Tile> cached = new HashSet<Tile>();
        readonly SemaphoreSlim decoders = new SemaphoreSlim(3);
        int generation;

        static (string glyph, string color) TypeStyle(SlotKind kind)
        {
            switch (kind)
            {
                case SlotKind.Manual: return ("\uE74E",Accent);
                case SlotKind.Auto: return ("\uE895",Teal);
                case SlotKind.Quick: return ("\uE945",Warning);
                case SlotKind.Exit: return ("\uE7E8","StatusText");
                default: return ("\uE8B7",Muted);
            }
        }

        static DockPanel SectionHeading(SlotKind kind,int count)
        {
            var header = new DockPanel { Tag = kind };
            header.Children.Add(Text(Slot.Categories[(int)kind] + "存档",17,Ink,true));
            header.Children.Add(Space(Text(count.ToString(),13,Muted),l:9));
            return Space(header,l:1,t:5,r:15,b:13);
        }

        void FitFilterBar()
        {
            bool clear = Btn("ClearFilters").Visibility == Visibility.Visible;
            bool compact = Window.ActualWidth < 1030;
            bool labels = b == null || Window.ActualWidth >= (clear ? 1080 : 1010);
            Txt("GalleryLabel").Visibility = Txt("RouteLabel").Visibility = Show(labels);
            foreach (Button item in Get<StackPanel>("Tabs").Children)
            {
                var text = (TextBlock)item.Content;
                bool tight = compact && clear && slots.Count >= 100;
                text.FontSize = tight ? 13 : 14;
                item.Padding = tight ? new Thickness(2,9,2,11) : new Thickness(6,9,6,11);
                item.Margin = new Thickness(0,0,compact ? 3 : 16,0);
            }
        }

        void DrawCards(bool turning = false)
        {
            if (!turning) CancelSlotDrag();
            generation++;
            var tabs = Get<StackPanel>("Tabs");
            tabs.Children.Clear();
            string[] names = { "全部", "有差异", "已同步" };
            var byType = slots.Where(s => category == 0 || (int)s.Kind + 1 == category).ToList();
            int[] counts = { byType.Count, byType.Count(s => s.Different), byType.Count(s => s.State == Status.Equal) };
            for (int i = 0; i < (b == null ? 1 : 3); i++)
            {
                int j = i;
                bool active = i == tab;
                var item = Button(Text(names[i] + "  " + counts[i], 14, active ? Accent : Muted, active),
                    () => { tab = j; DrawCards(); }, "FilterTab");
                if (active) item.BorderBrush = Paint(Accent);
                tabs.Children.Add(item);
            }
            Btn("Type").Content = Row(Icon("\uE71C",Muted,13),Space(Text(Categories[category],13,category == 0 ? Muted : Accent),6),Space(Icon("\uE70D",Muted,10),6));
            var label = sort == SlotSort.Number && !Paged ? "槽位顺序" : Sorts[(int)sort];
            Btn("Sort").Content = Row(Icon("\uE8CB",Muted,14),Space(Text(label,13,Muted),6),Space(Icon("\uE70D",Muted,10),6));
            Btn("Sort").ToolTip = "在「全部」中按页显示手动档，保留空位。筛选状态或按时间排序时只显示符合条件的存档。";
            IEnumerable<Slot> visible = byType.Where(s => tab == 0 || (tab == 1 ? s.Different : s.State == Status.Equal));
            if (sort == SlotSort.Oldest || sort == SlotSort.Newest) visible = Library.Ordered(visible,sort);
            var panel = Get<StackPanel>("Cards");
            panel.Children.Clear();
            tiles.Clear();
            cached.Clear();
            pageGrid = null;
            dropCells.Clear();
            pageLinks.Clear();
            // Keep empty pages as drop targets if any source or engine
            // mirror exists. An entirely empty library needs a next action.
            bool pages = Paged && (slots.Count > 0 || book.Used.Any());
            if (pages)
            {
                DrawManualPage(panel);
                visible = visible.Where(s => s.Kind != SlotKind.Manual);
            }
            else if (sort == SlotSort.Number && tab == 0 && category <= 1 && book?.Problem != null && slots.Count > 0)
                panel.Children.Add(Space(Paragraph(book.Problem + "，已按列表显示，暂停空位拖放。",Muted,13),b:10));
            foreach (var group in visible.GroupBy(s => s.Kind))
            {
                panel.Children.Add(SectionHeading(group.Key,group.Count()));
                var cards = new WrapPanel { Tag = group.Key };
                foreach (var slot in group) cards.Children.Add(Card(slot));
                panel.Children.Add(cards);
            }
            Txt("NoSlotText").Text = slots.Count == 0 ? (a?.Problem != null || b?.Problem != null ?
                "存档目录读取不完整，请检查位置和访问权限。" : game?.Season > 0 && b == null ?
                "本季游戏目录还没有存档。启动游戏保存后，按 F5 刷新。" : "所选位置还没有存档。在游戏中保存后，按 F5 刷新。") :
                byType.Count == 0 ? "没有这类存档，可切回「所有类型」查看" :
                tab == 1 && counts[1] == 0 ? "当前筛选范围内的存档已全部同步" : "没有符合筛选条件的存档";
            bool empty = !pages && tiles.Count == 0;
            bool filtered = category != 0 || tab != 0;
            Get<StackPanel>("NoSlots").Visibility = Show(empty);
            Btn("ResetFilter").Visibility = Show(empty && filtered && slots.Count > 0);
            Btn("ClearFilters").Visibility = Show(filtered && (!empty || slots.Count == 0));
            FitFilterBar();
            Get<ScrollViewer>("Scroll").ScrollToTop();
            ResizeCards();
        }

        FrameworkElement CardStatus(Status state)
        {
            if (state == Status.Broken || state == Status.Conflict) return Badge(state);
            if (state == Status.Equal)
                return Row(Space(Icon("\uE73E","SyncText",13),r:4),Text("已同步",12,"SyncText"));
            bool left = state == Status.OnlyA;
            var shelf = left ? a : b;
            string id = left ? "A" : "B";
            string name = shelf != null && a?.Kind != b?.Kind ? "仅" + shelf.Kind : "仅 " + id;
            var label = Text(name,12,"StatusText");
            label.ToolTip = id + "   " + shelf?.Caption + "\n" + shelf?.Path;
            return label;
        }

        Button Card(Slot slot)
        {
            var stack = new StackPanel();
            var pic = Box(Text("暂无预览",13,Muted), "Placeholder", 0);
            ((TextBlock)pic.Child).HorizontalAlignment = HorizontalAlignment.Center;
            pic.CornerRadius = new CornerRadius(10,10,0,0);
            stack.Children.Add(pic);
            var line = new DockPanel();
            line.Height = 22;
            if (slot.State != Status.Single)
            {
                var status = Space(CardStatus(slot.State),l:6);
                DockPanel.SetDock(status, Dock.Right);
                line.Children.Add(status);
            }
            var name = slot.Best.SaveName;
            bool named = !string.IsNullOrWhiteSpace(name) && name != slot.Title && name != slot.Id;
            var title = Text(slot.Kind == SlotKind.Manual ? slot.Id : slot.Title,15,Ink,true);
            title.FontWeight = FontWeights.Bold;
            line.Children.Add(title);
            if (named) line.Children.Add(Space(Text(name,14,"Secondary"),l:9));
            stack.Children.Add(Space(line,13,9,13,0));
            var info = new DockPanel();
            info.Height = 18;
            info.Children.Add(Text(Date(slot.Best),13,Muted));
            if (!string.IsNullOrWhiteSpace(slot.Best.GameVersion))
            {
                string value = slot.Best.GameVersion.Replace('_',' ');
                var version = Space(Text((char.IsDigit(value[0]) ? "v" : "") + value,12,Muted),8);
                version.TextAlignment = TextAlignment.Right;
                info.Children.Add(version);
            }
            stack.Children.Add(Space(info,13,3,13,11));
            var button = Button(stack, () => Details(slot), "Card");
            button.ContextMenu = SlotMenu(slot);
            string hint = slot.Name +
                (string.IsNullOrWhiteSpace(slot.Best.GameVersion) ? "" : "   ·   " + slot.Best.GameVersion.Replace('_',' ')) +
                (named ? "\n" + name : "") +
                (slot.State == Status.Conflict ? "\n预览为较新的一份，点击对照两边" : "\n点击查看详情，右键整理存档");
            if (book?.Problem == null && OccupiedDrop.Usable(slot))
            {
                hint += Paged ? "\n拖到空位可复制或移动，拖到存档可覆盖或交换" : "\n拖到其他存档可覆盖或交换位置";
                button.Tag = slot;
            }
            button.ToolTip = hint;
            ToolTipService.SetInitialShowDelay(button,900);
            ToolTipService.SetBetweenShowDelay(button,0);
            button.ToolTipOpening += (_, e) => e.Handled = slotDrag?.Ghost != null;
            var tile = new Tile { Slot = slot, Control = button, Picture = pic };
            tiles.Add(tile);
            return Space(button,r:15,b:16);
        }

        void ResizeCards()
        {
            double space = Get<StackPanel>("Cards").ActualWidth;
            if (space < 30) return;
            int columns = Math.Max(1, (int)(space / 247));
            double width = Math.Floor(space / columns) - 15;
            double manualWidth = SizeManualPage(space);
            foreach (var t in tiles)
            {
                bool paged = pageGrid != null && t.Slot.Kind == SlotKind.Manual;
                double w = paged ? manualWidth : width;
                t.Control.Width = paged ? double.NaN : width;
                t.Picture.Height = Math.Round((w - 2)*9/16);
            }
            Window.Dispatcher.BeginInvoke(new Action(LoadVisible),System.Windows.Threading.DispatcherPriority.Loaded);
        }

        void LoadVisible()
        {
            int gen = generation;
            var scroll = Get<ScrollViewer>("Scroll");
            if (scroll.ViewportHeight == 0) return;
            // Keep only a few rows around the viewport decoded, even after
            // scrolling through a library with hundreds of autosaves.
            foreach (var t in cached.ToArray())
            {
                double y = t.Control.TranslatePoint(new Point(0,0),scroll).Y;
                if (y > -1300 && y < scroll.ViewportHeight + 1200) continue;
                t.Loading = false;
                t.Request++;
                t.Picture.Background = Paint("Placeholder");
                t.Picture.Child = new TextBlock { Text = "加载预览…", FontSize = 13, Foreground = Paint(Muted),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                cached.Remove(t);
            }
            foreach (var t in tiles)
            {
                if (t.Loading || !t.Slot.Best.HasPreview) continue;
                double y = t.Control.TranslatePoint(new Point(0,0), scroll).Y;
                if (y > scroll.ViewportHeight + 340) break;
                if (y < -520) continue;
                t.Loading = true;
                cached.Add(t);
                _ = LoadImage(t, gen, ++t.Request);
            }
        }

        async Task LoadImage(Tile tile, int gen, int request)
        {
            await decoders.WaitAsync();
            try
            {
                if (gen != generation || tile.Request != request) return;
                var entry = tile.Slot.Best;
                var image = await Task.Run(() => SaveReader.Preview(entry.Path, 630,entry.Hash));
                if (gen != generation || tile.Request != request) return;
                if (image == null && tile.Picture.Child is TextBlock hint)
                    hint.Text = "预览不可用，请刷新";
                if (image != null) SetPicture(tile, image);
            }
            finally { decoders.Release(); }
        }

        static void SetPicture(Tile tile, BitmapSource image)
        {
            tile.Picture.Child = null;
            tile.Picture.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }
    }
}
