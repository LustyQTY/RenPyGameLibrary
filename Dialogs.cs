using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SaveManager
{
    partial class Manager
    {
        class Popup
        {
            public Window Win;
            public StackPanel Header = new StackPanel();
            public StackPanel List = new StackPanel();
            public ScrollViewer Scroll;
            public StackPanel Actions = new StackPanel { Orientation = Orientation.Horizontal };
            public DockPanel Bottom = new DockPanel();
            public void Close() => Win.Close();
            public void Show() => Win.ShowDialog();
        }

        static TextBlock Paragraph(string text, string color = Muted, int size = 13)
        {
            var p = Text(text,size,color);
            p.TextWrapping = TextWrapping.Wrap;
            p.TextTrimming = TextTrimming.None;
            p.LineHeight = size + 8;
            return p;
        }

        Popup Dialog(string title, double width = 710, double height = 570, string note = null)
        {
            var p = new Popup();
            p.Win = new Window { Title = title + "  ·  Ren’Py 游戏库", Owner = Window,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                Width = Math.Min(width, SystemParameters.WorkArea.Width - 20),
                Height = Math.Min(height,SystemParameters.WorkArea.Height - 22),
                MinWidth = Math.Min(width, Math.Min(680,SystemParameters.WorkArea.Width - 20)), MinHeight = 370,
                Background = Paint("DialogFill"), Foreground = Paint(Ink), Resources = Window.Resources,
                FontFamily = Window.FontFamily, FontSize = 14, UseLayoutRounding = true };
            p.Win.SourceInitialized += (_,__) => ApplyTitleBar(p.Win);
            TextOptions.SetTextFormattingMode(p.Win, TextFormattingMode.Display);
            p.Win.KeyDown += (_, e) => { if (e.Key == Key.Escape) p.Close(); };
            var outer = new DockPanel { Margin = new Thickness(23,18,23,18) };
            p.Win.Content = outer;
            DockPanel.SetDock(p.Header,Dock.Top);
            p.Header.Children.Add(Text(title,21,Ink,true));
            if (note != null) p.Header.Children.Add(Space(Paragraph(note),t:6));
            outer.Children.Add(Space(p.Header,b:16));
            DockPanel.SetDock(p.Bottom,Dock.Bottom);
            DockPanel.SetDock(p.Actions,Dock.Right);
            p.Bottom.Children.Add(p.Actions);
            outer.Children.Add(Space(p.Bottom,t:15));
            p.Scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = p.List };
            outer.Children.Add(p.Scroll);
            return p;
        }

        static Border Surface(UIElement child, double pad = 14)
        {
            var box = Box(child,Paper,9,new Thickness(pad));
            box.BorderThickness = new Thickness(1);
            box.BorderBrush = Paint(Line);
            return box;
        }

        static Grid Columns(params double[] widths)
        {
            var grid = new Grid();
            foreach (double width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition {
                Width = width > 0 ? new GridLength(width) : new GridLength(-width,GridUnitType.Star) });
            return grid;
        }

        static void In(Grid grid, int index, UIElement element)
        {
            Grid.SetColumn(element,index);
            grid.Children.Add(element);
        }

        static string ChooseFolder(Window owner) =>
            FolderPicker.Open(new System.Windows.Interop.WindowInteropHelper(owner).Handle);

        void Pick(bool left) => PickWindow(left).Show();

        Popup PickWindow(bool left)
        {
            var p = Dialog(left ? "切换目录 A" : "切换目录 B",770,600,
                game.Season > 0 ? "各季可能共用系统存档。请核对来源和版本，切换对照目录不会切换启动程序。" :
                "切换只会更改对照目录。跨版本时，请核对游戏名和路径。");
            NameScope.SetNameScope(p.Win,new NameScope());
            var search = Field("");
            search.MaxLength = 1024;
            search.Padding = new Thickness(11,6,45,6);
            const string prompt = "搜索游戏名、版本或目录路径";
            System.Windows.Automation.AutomationProperties.SetName(search,prompt);
            var hint = Text(prompt,13,Muted);
            hint.IsHitTestVisible = false;
            var clear = Button(Icon("\uE711"),() => { search.Clear(); search.Focus(); },"Plain");
            clear.ToolTip = "清除搜索";
            System.Windows.Automation.AutomationProperties.SetName(clear,"清除搜索");
            clear.HorizontalAlignment = HorizontalAlignment.Right;
            clear.VerticalAlignment = VerticalAlignment.Center;
            var field = new Grid();
            field.Children.Add(search);
            field.Children.Add(Space(hint,l:12));
            field.Children.Add(Space(clear,r:3));
            p.Header.Children.Add(Space(field,t:11,r:6));
            p.Win.RegisterName("PairSearch",search);
            p.Win.RegisterName("PairClear",clear);
            var other = left ? b : a;
            var current = left ? a : b;
            var ordered = ComparableShelves.Where(s => s != other && (other == null || game.Owns(other) || game.Owns(s)))
                .OrderByDescending(s => s.Key == game.Key).ThenByDescending(s => s == current)
                .ThenByDescending(s => game.Season > 0 && s.Where.IsAppData).ThenBy(s => s.Title);
            var entries = new List<(Button Row, string Terms, bool Other)>();
            var heading = Space(Row(Text("其他目录",15,Ink,true),
                Space(Text("新版更改了存档目录名时，可在这里选择",13,Muted),12)),t:12,b:10);
            foreach (var s in ordered)
            {
                if (s.Key != game.Key && heading.Parent == null) p.List.Children.Add(heading);
                var label = new StackPanel();
                var top = Columns(-1,210,126);
                var title = Text(s.Title,15,current == s ? Accent : Ink,true);
                title.ToolTip = s.Title;
                In(top,0,Space(title,r:12));
                var caption = Text(s.Caption,13,Ink);
                caption.ToolTip = s.Caption;
                In(top,1,Space(caption,r:6));
                var status = Row();
                status.HorizontalAlignment = HorizontalAlignment.Right;
                if (s == current)
                {
                    status.Children.Add(Icon("\uE73E",Accent,13));
                    status.Children.Add(Space(Text("已选",13,Accent,true),5,r:14));
                }
                status.Children.Add(Text(s.Files.Count + " 份",13,Muted));
                In(top,2,status);
                label.Children.Add(top);
                label.Children.Add(Space(Paragraph(s.Path),t:6));
                var button = Button(label, () => {
                    p.Close();
                    if (current == s) return;
                    if (left && other == null && s != a) StorePair(game, s, a);
                    else StorePair(game, left ? s : a, left ? b : s);
                    tab = 0;
                    Select(game);
                });
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Padding = new Thickness(16,12,16,12);
                if (current == s) { button.Background = Paint(Lilac); button.BorderBrush = Paint(Accent); }
                p.List.Children.Add(Space(button,r:6,b:8));
                entries.Add((button,string.Join(" ",s.Title,s.Caption,s.Version,s.Path,s.Key),s.Key!=game.Key));
            }
            var empty = Paragraph("");
            p.List.Children.Add(empty);
            p.Win.RegisterName("PairEmpty",empty);
            void Filter()
            {
                string term = search.Text.Trim();
                hint.Visibility = Show(search.Text.Length == 0);
                clear.Visibility = Show(search.Text.Length > 0);
                bool any = false, otherVisible = false;
                foreach (var entry in entries)
                {
                    bool match = entry.Terms.IndexOf(term,StringComparison.OrdinalIgnoreCase) >= 0;
                    entry.Row.Visibility = Show(match);
                    any |= match;
                    otherVisible |= match && entry.Other;
                }
                heading.Visibility = Show(otherVisible);
                empty.Visibility = Show(!any);
                empty.Text = term.Length == 0 ? "还没有其他目录。请添加新版游戏的根目录，或选择游戏库进行扫描。" :
                    "没找到匹配的目录。试试其他名称或路径，或清除搜索查看全部目录。";
                p.Scroll.ScrollToTop();
            }
            Filter();
            search.TextChanged += (_,__) => Filter();
            var reset = Button("恢复默认配对", () => {
                if (prefs.Pairs.TryGetValue(game.PreferenceKey,out string[] previous))
                {
                    prefs.Pairs.Remove(game.PreferenceKey);
                    try { prefs.Save(config); }
                    catch (Exception ex)
                    {
                        prefs.Pairs[game.PreferenceKey] = previous;
                        MessageBox.Show(p.Win,ex.Message,"未能恢复默认配对",MessageBoxButton.OK,MessageBoxImage.Warning);
                        return;
                    }
                }
                p.Close();
                Select(game);
                Toast("已恢复默认配对，存档文件未改动。");
            },"Plain");
            reset.IsEnabled = prefs.Pairs.ContainsKey(game.PreferenceKey) || a != game.First || b != game.Second;
            reset.ToolTip = reset.IsEnabled ? "忘记为本游戏手动选择的目录，恢复自动配对" : "当前已使用默认配对";
            ToolTipService.SetShowOnDisabled(reset,true);
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            p.Bottom.Children.Add(reset);
            p.Actions.Children.Add(Button("取消",p.Close));
            p.Actions.Children.Add(Space(Button("添加文件夹", async () => {
                string path;
                try { path = ChooseFolder(p.Win); }
                catch (Exception ex) { MessageBox.Show(p.Win,ex.Message,"无法选择文件夹");return; }
                if (path == null) return;
                p.Close();
                await AddPaths(new[] {path},left);
            },"Primary"),10));
            return p;
        }

        void Settings() => SettingsWindow(ChooseFolder,(all,added) => _ = Scan(all,added)).Show();

        Popup SettingsWindow(Func<Window,string> choose,Action<bool,string> refresh)
        {
            var p = Dialog("扫描与设置",740,680);
            var appearance = Columns(112,-1,8,-1,8,-1);
            In(appearance,0,Text("外观",15,Ink,true));
            KeyboardNavigation.SetTabNavigation(appearance,KeyboardNavigationMode.Once);
            NameScope.SetNameScope(p.Win,new NameScope());
            void ThemeOption(int column, string mode, string label, string glyph)
            {
                var icon = new TextBlock { Text = glyph, FontSize = 16, VerticalAlignment = VerticalAlignment.Center,
                    FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") };
                var option = new RadioButton {
                    Name = "Theme" + mode, GroupName = "Appearance", Style = (Style)Window.Resources["ThemeOption"],
                    Content = Row(Space(icon,r:8),new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }),
                    IsChecked = prefs.Theme == mode
                };
                System.Windows.Automation.AutomationProperties.SetName(option,label);
                p.Win.RegisterName(option.Name,option);
                option.Checked += (_,__) => SetTheme(mode);
                In(appearance,column,option);
            }
            ThemeOption(1,"System","跟随系统","\uE7F4");
            ThemeOption(3,"Light","浅色","\uE706");
            ThemeOption(5,"Dark","深色","\uE708");
            p.List.Children.Add(Space(Surface(appearance,16),r:6,b:12));

            var hot = new CheckBox { Content = "使用快捷键调出游戏库并刷新", IsChecked = hotkey,
                Foreground = Paint(Ink), Padding = new Thickness(6,0,0,0), VerticalContentAlignment = VerticalAlignment.Center };
            hot.Click += (_, __) => {
                bool wanted = hot.IsChecked == true;
                SetHotkey(wanted);
                hot.IsChecked = hotkey;
                if (!hotkey && wanted) MessageBox.Show(p.Win,"快捷键已被占用，请关闭占用 Ctrl + Alt + F9 的程序后重试。","无法开启快捷键");
                Remember();
            };
            var help = new StackPanel();
            var shortcut = new DockPanel();
            var keys = Box(Text("Ctrl + Alt + F9",12,Accent,true),Lilac,5,new Thickness(9,3,9,3));
            DockPanel.SetDock(keys,Dock.Right);
            shortcut.Children.Add(keys);
            shortcut.Children.Add(hot);
            help.Children.Add(shortcut);
            help.Children.Add(Space(Paragraph("管理器最小化后仍可用。等游戏保存完成后再刷新，同步或撤销前请退出游戏。"),l:22,t:3));
            help.Children.Add(new Border { Background = Paint(Line), Height = 1, Margin = new Thickness(0,12,0,12) });
            var search = new CheckBox { Content = "启动后在后台扫描本地磁盘", IsChecked = prefs.SearchDrives,
                Foreground = Paint(Ink), Padding = new Thickness(6,0,0,0), VerticalContentAlignment = VerticalAlignment.Center };
            search.Click += (_,__) => {
                prefs.SearchDrives = search.IsChecked == true;
                if (!prefs.SearchDrives) exploring?.Cancel();
                Remember();
            };
            help.Children.Add(search);
            help.Children.Add(Space(Paragraph("自动查找额外的游戏位置。关闭后，启动时只扫描下方目录。"),l:22,t:4));
            p.List.Children.Add(Space(Surface(help,16),r:6,b:16));
            var locations = new DockPanel();
            var add = new Button { Content = "添加文件夹" };
            p.Win.RegisterName("RootAdd",add);
            DockPanel.SetDock(add,Dock.Right);
            locations.Children.Add(add);
            locations.Children.Add(Text("扫描位置",16,Ink,true));
            p.List.Children.Add(Space(locations,r:6));
            p.List.Children.Add(Space(Paragraph("移除目录会停止单独扫描，保留所有文件。默认目录或全盘扫描仍可能找到这些游戏。"),t:4,b:10));
            var roots = new StackPanel();
            var defaults = new[] {appRoot}.Concat(defaultRoots()).Distinct(Library.IgnoreCase).ToList();
            var extra = prefs.Roots.Except(defaults,Library.IgnoreCase).ToArray();
            // Keep directory edits separate from the immediate appearance and shortcut preferences.
            // A theme change must never persist a pending removal.
            var removed = new HashSet<string>(Library.IgnoreCase);
            var added = new List<string>();
            var custom = new StackPanel();
            p.Win.RegisterName("RootRows",custom);
            roots.Children.Add(Space(Text("额外目录",13,Muted,true),b:4));
            roots.Children.Add(custom);
            roots.Children.Add(new Border { Background = Paint(Line), Height = 1, Margin = new Thickness(0,10,0,12) });
            roots.Children.Add(Space(Text("默认目录",13,Muted,true),b:5));
            foreach (var path in defaults)
                roots.Children.Add(Space(Paragraph(path,Ink),t:3,b:3));
            p.List.Children.Add(Space(Surface(roots,16),r:6,b:12));
            p.List.Children.Add(Paragraph("整理槽位时单独列出引擎的 sync 目录。只处理 .save，保留 persistent 和系统密钥。"));
            var status = Text("",13,Muted);
            p.Bottom.Children.Add(Space(status,r:8));
            var scan = Button("扫描本地磁盘",() => { p.Close(); refresh(true,null); });
            scan.ToolTip = "会记住本次全盘扫描找到的游戏位置";
            var cancel = Button("放弃目录更改",p.Close);
            var save = new Button { Style = (Style)Window.Resources["Primary"] };
            p.Win.RegisterName("RootCancel",cancel);
            p.Win.RegisterName("RootSave",save);
            p.Actions.Children.Add(scan);
            p.Actions.Children.Add(cancel);
            p.Actions.Children.Add(Space(save,l:10));
            bool Changed() => added.Count + removed.Count > 0;
            void Render()
            {
                custom.Children.Clear();
                if (added.Count == 0 && extra.Length == 0)
                    custom.Children.Add(Space(Paragraph("还没有额外目录。可添加游戏、游戏库或存档文件夹。"),t:3,b:3));
                foreach (var path in added.AsEnumerable().Reverse().Concat(extra))
                {
                    bool pending = added.Contains(path,Library.IgnoreCase), omit = removed.Contains(path);
                    var entry = new DockPanel();
                    var action = Button(pending ? "取消添加" : omit ? "撤回移除" : "移除",() => {
                        if (pending) added.Remove(path);
                        else if (!removed.Add(path)) removed.Remove(path);
                        Render();
                    },"Plain");
                    action.Tag = path;
                    action.Foreground = Paint(omit || pending ? Accent : Muted);
                    action.ToolTip = action.Content + "　" + path;
                    DockPanel.SetDock(action,Dock.Right);
                    entry.Children.Add(action);
                    if (pending || omit)
                        entry.Children.Add(Space(Text(pending ? "待添加" : "待移除",13,pending ? Accent : Warning,true),r:10));
                    entry.Children.Add(Space(Paragraph(path,omit ? Muted : Ink),r:8));
                    custom.Children.Add(Space(entry,t:2));
                }
                scan.Visibility = Show(!Changed());
                cancel.Visibility = Show(Changed());
                save.Content = Changed() ? "保存并刷新" : "完成";
                status.Text = Changed() ? $"待添加 {added.Count} 个目录，待移除 {removed.Count} 个目录" : "外观、快捷键和启动选项即时生效";
            }
            add.Click += (_,__) => {
                string path;
                try { path = choose(p.Win); }
                catch (Exception ex) { MessageBox.Show(p.Win,ex.Message,"无法选择文件夹");return; }
                if (path == null) return;
                if (!removed.Remove(path))
                {
                    if (defaults.Contains(path,Library.IgnoreCase) || extra.Contains(path,Library.IgnoreCase) ||
                        added.Contains(path,Library.IgnoreCase))
                    { status.Text = "这个文件夹已在扫描列表中。";return; }
                    added.Add(path);
                }
                Render();
                custom.Children.OfType<DockPanel>().FirstOrDefault(row => row.Children.OfType<Button>()
                    .Any(button => Library.IgnoreCase.Equals(button.Tag as string,path)))?.BringIntoView();
            };
            save.Click += (_,__) => {
                if (!Changed()) { p.Close();return; }
                var original = prefs.Roots;
                prefs.Roots = original.Where(path => !removed.Contains(path)).Concat(added).ToList();
                try { prefs.Save(config); }
                catch (Exception ex)
                {
                    prefs.Roots = original;
                    MessageBox.Show(p.Win,ex.Message,"未能保存扫描目录",MessageBoxButton.OK,MessageBoxImage.Warning);
                    return;
                }
                if (removed.Count > 0)
                {
                    exploring?.Cancel();
                    discovered.ExceptWith(removed);
                }
                if (added.Count > 0) Get<TextBox>("Search").Clear();
                p.Close();
                refresh(false,added.LastOrDefault());
            };
            Render();
            return p;
        }

        void History()
        {
            try
            {
                var records = sync.History();
                var p = Dialog("备份记录",730,540,
                    "同步、恢复和整理槽位前会自动备份。撤销后仍会保留备份文件。");
                if (records.Count == 0)
                {
                    var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                    var symbol = Box(Icon("\uE81C",Accent,23),Lilac,24,new Thickness(12));
                    symbol.HorizontalAlignment = HorizontalAlignment.Center;
                    empty.Children.Add(symbol);
                    var title = Text("暂无可撤销的操作",16,Ink,true);
                    title.HorizontalAlignment = HorizontalAlignment.Center;
                    empty.Children.Add(Space(title,t:12,b:5));
                    empty.Children.Add(Paragraph("可撤销的批次会按时间显示在这里。"));
                    p.List.Children.Add(Space(empty,t:56));
                }
                foreach (var record in records)
                {
                    var row = new DockPanel();
                    var undo = Button("撤销此批次", async () => {
                        if (!Confirm(p.Win, "撤销这次操作？", record.Title + "\n\n将还原以下目录\n" +
                            string.Join("\n",record.Targets) + "\n\n请先退出游戏。将恢复被删除或覆盖的文件，移除本批新增的副本，最多涉及 " + record.Count + " 份文件。若发现操作后的新进度，将停止撤销。")) return;
                        p.Close();
                        await Write(() => sync.Undo(record.Id), "已撤销操作，原备份仍保留。",record.Targets);
                    });
                    undo.IsEnabled = string.IsNullOrEmpty(record.Problem);
                    undo.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(undo,Dock.Right);
                    row.Children.Add(undo);
                    var info = new StackPanel();
                    var title = Text(record.Title,15,Ink,true);
                    title.ToolTip = record.Title;
                    info.Children.Add(title);
                    if (record.Problem == null)
                        info.Children.Add(Space(Text(record.Time.ToString("yyyy-MM-dd HH:mm:ss") + "    ·    " + record.Count + " 份文件",13,Muted),t:6));
                    row.Children.Add(Space(info,r:8));
                    var card = new StackPanel();
                    card.Children.Add(row);
                    card.Children.Add(Space(Paragraph(record.Problem ?? string.Join("\n",record.Targets ?? Array.Empty<string>()),
                        record.Problem == null ? Muted : Danger),t:8));
                    p.List.Children.Add(Space(Surface(card,16),b:10,r:6));
                }
                var open = Button("打开备份文件夹", () => Reveal(backupRoot),"Plain");
                open.HorizontalAlignment = HorizontalAlignment.Left;
                open.IsEnabled = Directory.Exists(backupRoot);
                open.ToolTip = backupRoot;
                p.Bottom.Children.Add(open);
                p.Actions.Children.Add(Button("完成",p.Close,"Primary"));
                p.Show();
            }
            catch (Exception ex) { Error(ex); }
        }

        Popup DetailWindow(Slot slot, Shelf source = null, Shelf target = null)
        {
            var a = source ?? this.a;
            var b = source == null ? this.b : target;
            var p = Dialog(slot.Title, b == null ? 595 : 965, 702, slot.Name);
            var grid = b == null ? Columns(-1) : Columns(-1,14,-1);
            var favorites=new List<(Button,Shelf,SaveEntry)>();
            StackPanel Side(Shelf shelf, SaveEntry e, string key)
            {
                var stack = new StackPanel();
                var head = new DockPanel();
                head.Children.Add(Space(Tag(key),r:9));
                if (source == null && e != null && string.IsNullOrEmpty(e.Error))
                {
                    var save=new Button { Name="Favorite"+key, Content="收藏", Style=(Style)Window.Resources["Plain"], IsEnabled=false };
                    favorites.Add((save,shelf,e));
                    DockPanel.SetDock(save,Dock.Right);
                    head.Children.Add(save);
                }
                head.Children.Add(Text(shelf.Caption,14,Ink,true));
                stack.Children.Add(head);
                var image = e == null ? null : SaveReader.Preview(e.Path,1200,e.Hash);
                var placeholder = Text(e == null ? "此处没有该槽位" : e.HasPreview ? "预览不可用，请刷新后检查" : "暂无预览",14,Muted);
                placeholder.HorizontalAlignment = HorizontalAlignment.Center;
                var preview = Box(image == null ? (UIElement)placeholder : new Image { Source = image, Stretch = Stretch.Uniform },
                    image == null ? "Placeholder" : "PreviewMat", 5);
                preview.Height = 216;
                stack.Children.Add(Space(preview,t:12,b:13));
                if (e != null)
                {
                    stack.Children.Add(Text(Date(e,true),18,Ink,true));
                    stack.Children.Add(Space(Text(e.HasEmbeddedTime ? "存档内记录的时间" : "文件修改时间",12,Muted),t:3,b:8));
                    if (!string.IsNullOrEmpty(e.Error)) stack.Children.Add(Paragraph(e.Error,Danger));
                    if (e.SaveName.Length > 0)
                    {
                        var title = Text(e.SaveName,14,Ink,true);
                        title.ToolTip = e.SaveName;
                        stack.Children.Add(Space(title,b:4));
                    }
                    string runtime = e.PlaySeconds >= 0 ? $"   ·   游玩 {(int)(e.PlaySeconds / 3600)} 小时 {(int)(e.PlaySeconds / 60) % 60} 分钟" : "";
                    stack.Children.Add(Paragraph("游戏版本  " + (e.GameVersion.Length > 0 ? e.GameVersion : "未知") + runtime));
                    stack.Children.Add(Paragraph("Ren’Py  " + (e.EngineVersion.Length > 0 ? e.EngineVersion : "未知") + $"   ·   {e.Size / 1024d:0.#} KB"));
                }
                stack.Children.Add(Space(Paragraph(shelf.Path,Muted,12),t:9));
                return stack;
            }
            In(grid,0,Surface(Side(a,slot.A,"A")));
            if (b != null) In(grid,2,Surface(Side(b,slot.B,"B")));
            BindFavorites(p,favorites);
            p.List.Children.Add(grid);
            var status = Badge(slot.State);
            status.HorizontalAlignment = HorizontalAlignment.Left;
            p.Bottom.Children.Add(status);
            if (source == null)
            {
                var manage = Button("整理槽位", () => OpenSlotEditor(slot,SlotAction.Copy,p));
                manage.ToolTip = "复制或移动到指定的页码和格号";
                manage.IsEnabled = SlotEditor.Numbered(slot) && !slot.Incomplete;
                var delete = Button("删除存档", () => OpenSlotEditor(slot,SlotAction.Delete,p),"Plain");
                delete.Foreground = Paint(Danger);
                delete.IsEnabled = !slot.Incomplete;
                p.Actions.Children.Add(Space(delete,r:8));
                p.Actions.Children.Add(Space(manage,r:10));
            }
            p.Actions.Children.Add(Button("关闭", p.Close));
            if (slot.CanCopy && source == null)
            {
                void One(Direction d)
                {
                    try { Approve(p,new[] {slot.Plan(d,a,b)},a,b); }
                    catch (Exception ex) { MessageBox.Show(p.Win,ex.Message,"操作未完成"); }
                }
                if (slot.B != null) p.Actions.Children.Add(Space(Button("复制 B → A",() => One(Direction.ToA)),10));
                if (slot.A != null) p.Actions.Children.Add(Space(Button("复制 A → B",() => One(Direction.ToB)),10));
            }
            return p;
        }

        void Details(Slot slot) => DetailWindow(slot).Show();
    }
}
