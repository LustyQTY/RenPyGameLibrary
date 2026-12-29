using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SaveManager
{
    partial class Manager
    {
        private Popup GalleryPicker(GalleryReport report, string[] paths, Action<GallerySelection> accept,
            GalleryRoute[] routes = null)
        {
            var entries = (report.entries ?? Array.Empty<GalleryEntry>())
                .Where(e => e?.fields != null && e.fields.Length > 0).ToArray();
            var enabled = new HashSet<string>(report.enabled ?? Array.Empty<string>(), StringComparer.Ordinal);
            var opened = entries.ToDictionary(e => e, e => e.fields.Count(enabled.Contains));
            bool IsOpen(GalleryEntry e) => opened[e] == e.fields.Length;
            string Name(GalleryEntry e) => string.IsNullOrWhiteSpace(e.name) ? e.fields[0] : e.name;
            string Kind(GalleryEntry e) => string.IsNullOrWhiteSpace(e.kind) ? "其他画廊" : e.kind;
            var p = Dialog("选择画廊项目", 780, 680);
            var title = (TextBlock)p.Header.Children[0];
            var selection = new StackPanel();
            var tools = new StackPanel();
            p.Header.Children.Add(tools);
            tools.Children.Add(Space(Paragraph($"共识别 {entries.Length} 项，已解锁 {entries.Count(IsOpen)} 项。勾选要更改的项目，下一步可核对写入位置。"), t:5));
            if (!string.IsNullOrWhiteSpace(report.reason))
            {
                var note = Paragraph(report.reason, Warning);
                note.MaxHeight = 42;
                note.ToolTip = report.reason;
                tools.Children.Add(Space(note, t:4));
            }

            var bar = Columns(-1, 115, 104);
            var search = new TextBox {
                Padding = new Thickness(32,7,28,7), VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1), MaxLength = 180
            };
            System.Windows.Automation.AutomationProperties.SetName(search, "搜索画廊项目");
            var input = new Grid();
            input.Children.Add(search);
            var glass = Icon("\uE721", Muted, 14);
            glass.HorizontalAlignment = HorizontalAlignment.Left;
            glass.IsHitTestVisible = false;
            input.Children.Add(Space(glass, l:10));
            var hint = Text("搜索名称或类型", 13, Muted);
            hint.IsHitTestVisible = false;
            input.Children.Add(Space(hint, l:33, r:30));
            var clearSearch = Button(Icon("\uE711", Muted, 12), () => { search.Clear(); search.Focus(); }, "Plain");
            clearSearch.HorizontalAlignment = HorizontalAlignment.Right;
            clearSearch.ToolTip = "清空搜索";
            input.Children.Add(clearSearch);
            In(bar, 0, input);
            var count = Text("", 14, Accent, true);
            p.Bottom.Children.Add(Space(count, r:8));

            // Filtering never changes a selection. The count includes hidden matches.
            var checks = new Dictionary<GalleryEntry, CheckBox>();
            var groups = new List<Action>();
            bool fromRoute = false;
            var noMatch = Paragraph("没有找到匹配的项目，请换个名称或清空搜索。");
            Button all=null, clear=null, lockButton=null, unlock=null;
            UIElement actions=null;
            all = Button("全选", () => Set(entries.Where(Visible), true));
            clear = Button("清空勾选", () => Set(entries, false));
            In(bar, 1, Space(all, l:10));
            In(bar, 2, Space(clear, l:8));
            var cancel = Button("取消", p.Close);
            lockButton = Button("回锁所选", () => Review(true));
            lockButton.Foreground = Paint(Danger);
            unlock = Button("解锁所选", () => Review(false), "Primary");
            actions = Row(cancel, Space(lockButton, l:8), Space(unlock, l:8));

            if (routes?.Length > 0)
            {
                var row = Columns(-1, 142);
                var source = new ComboBox { Name = "GalleryRouteSource", Height = 36, MaxDropDownHeight = 260, FontSize = 13 };
                System.Windows.Automation.AutomationProperties.SetName(source, "已收藏的路线档");
                source.Items.Add(new ComboBoxItem { Content = "选择路线档，仅勾选本次触发且尚未解锁的项目", IsEnabled = false });
                foreach (var route in routes)
                    source.Items.Add(new ComboBoxItem { Content = route.Caption, ToolTip = route.Caption, Tag = route });
                source.SelectedIndex = 0;
                GalleryRoute Current() => (source.SelectedItem as ComboBoxItem)?.Tag as GalleryRoute;
                var apply = Button("按路线勾选", () => {
                    var route = Current();
                    if (route == null || route.Pending.Length == 0) return;
                    search.Clear();
                    foreach (var check in checks.Values) check.IsChecked = false;
                    foreach (var entry in route.Pending) checks[entry].IsChecked = true;
                    fromRoute = true;
                    Refresh();
                    p.Scroll.ScrollToTop();
                });
                apply.IsEnabled = false;
                apply.ToolTip = "替换当前勾选并清空搜索。点击「解锁所选」后仍需核对并确认。";
                source.SelectionChanged += (_,__) => {
                    // Do not show the old route's checks under a different
                    // route name. Keep manual edits until the user applies.
                    if (fromRoute) Set(entries, false);
                    apply.IsEnabled = Current()?.Pending.Length > 0;
                    source.ToolTip = Current()?.Caption;
                };
                In(row, 0, source);
                In(row, 1, Space(apply, l:10));
                tools.Children.Add(Space(row, t:10));
            }
            tools.Children.Add(Space(bar, t:12));

            bool Selected(GalleryEntry e) => checks[e].IsChecked == true;
            bool Visible(GalleryEntry e) => checks[e].Visibility == Visibility.Visible;
            void Set(IEnumerable<GalleryEntry> items, bool value)
            {
                fromRoute = false;
                foreach (var entry in items) checks[entry].IsChecked = value;
                Refresh();
            }
            void Refresh()
            {
                foreach (var update in groups) update();
                var chosen = entries.Where(Selected).ToArray();
                int hidden = chosen.Count(e => !Visible(e));
                count.Text = $"已选 {chosen.Length} 项" + (hidden == 0 ? "" : $"   ·   其中 {hidden} 项在筛选外");
                all.IsEnabled = entries.Any(e => Visible(e) && !Selected(e));
                clear.IsEnabled = chosen.Length > 0;
                lockButton.IsEnabled = !fromRoute && chosen.Any(e => opened[e] > 0);
                unlock.IsEnabled = chosen.Any(e => !IsOpen(e));
            }
            void Filter()
            {
                string term = search.Text.Trim();
                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                clearSearch.Visibility = search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                all.Content = term.Length == 0 ? "全选" : "全选匹配项";
                foreach (var item in entries)
                {
                    bool hit = Name(item).IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        Kind(item).IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
                    checks[item].Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
                }
                noMatch.Visibility = entries.Any(Visible) ? Visibility.Collapsed : Visibility.Visible;
                Refresh();
                p.Scroll.ScrollToTop();
            }

            foreach (var category in entries.GroupBy(Kind))
            {
                var items = category.ToArray();
                var panel = new StackPanel();
                var card = Surface(panel, 12);
                var header = Columns(-1, 102, 100);
                var stat = Text("", 13, Muted);
                In(header, 0, Space(Text(category.Key, 15, Ink, true), l:3));
                In(header, 1, stat);
                var toggle = Button("", () => {
                    var shown = items.Where(Visible).ToArray();
                    Set(shown, !shown.All(Selected));
                }, "Plain");
                toggle.Foreground = Paint(Accent);
                toggle.FontSize = 13;
                In(header, 2, toggle);
                panel.Children.Add(header);
                panel.Children.Add(new Border { Height = 1, Background = Paint(Line), Margin = new Thickness(3,5,3,4) });
                groups.Add(() => {
                    int shown = items.Count(Visible);
                    int n = items.Count(e => Visible(e) && Selected(e));
                    card.Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
                    stat.Text = $"已选 {n} / {shown}";
                    toggle.Content = n == shown ? "取消全选" : "本组全选";
                });
                foreach (var e in items)
                {
                    var line = Columns(-1, 92);
                    In(line, 0, Space(Text(Name(e)), r:12));
                    bool partial = !IsOpen(e) && opened[e] > 0;
                    string state = IsOpen(e) ? "已解锁" : partial ? "部分解锁" : "未解锁";
                    var badge = Box(Text(state, 12, IsOpen(e) ? Success : partial ? Warning : Muted),
                        IsOpen(e) ? "SuccessFill" : partial ? WarningFill : "NeutralFill", 6, new Thickness(9,3,9,3));
                    badge.HorizontalAlignment = HorizontalAlignment.Right;
                    In(line, 1, badge);
                    var check = new CheckBox {
                        Content = line, Padding = new Thickness(11,6,5,6), IsChecked = false,
                        ToolTip = Name(e) + "\n" + string.Join("\n", e.fields)
                    };
                    System.Windows.Automation.AutomationProperties.SetName(check, Name(e) + "，" + state);
                    check.Click += (_,__) => { fromRoute = false; Refresh(); };
                    checks.Add(e, check);
                    panel.Children.Add(Space(check, l:4));
                }
                selection.Children.Add(Space(card, r:5, b:10));
            }
            selection.Children.Add(Space(noMatch, t:16));
            p.List.Children.Add(selection);
            p.Actions.Children.Add(actions);
            search.TextChanged += (_,__) => Filter();
            p.Win.KeyDown += (_,e) => {
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && tools.IsVisible)
                {
                    search.Focus();
                    search.SelectAll();
                    e.Handled = true;
                }
            };
            Filter();

            void Review(bool relock)
            {
                var chosen = entries.Where(Selected).ToArray();
                var affected = chosen.Where(e => relock ? opened[e] > 0 : !IsOpen(e)).ToArray();
                if (affected.Length == 0) return;
                double offset = p.Scroll.VerticalOffset;
                string verb = relock ? "回锁" : "解锁";
                title.Text = $"确认{verb} {affected.Length} 项";
                tools.Visibility = Visibility.Collapsed;
                var warning = Box(Paragraph(relock
                    ? "回锁会清除所选项目的已见和解锁标记，包括你游玩时获得的记录。之后可能需要重新游玩才能解锁。"
                    : "解锁会更新所选项目的画廊记录。重新启动游戏后即可查看。",
                    relock ? Danger : Accent, 14), relock ? "DangerFill" : Lilac, 8, new Thickness(14,10,14,10));
                p.Header.Children.Add(Space(warning, t:10));
                var notice = Paragraph("写入前会自动备份，可在「备份记录」中撤销。不会改动任何存档位。", Ink);
                p.Header.Children.Add(Space(notice, t:8));
                p.List.Children.Clear();
                var locations = new StackPanel();
                locations.Children.Add(Text("将备份并更新以下位置", 15, Ink, true));
                foreach (string path in paths) locations.Children.Add(Space(Paragraph(path), t:5));
                p.List.Children.Add(Space(Surface(locations), r:5, b:10));
                foreach (var group in affected.GroupBy(Kind))
                {
                    var list = new StackPanel();
                    list.Children.Add(Text($"{group.Key}   ·   {group.Count()} 项", 15, Ink, true));
                    list.Children.Add(Space(Paragraph(string.Join("   ·   ", group.Select(Name))), t:6));
                    p.List.Children.Add(Space(Surface(list), r:5, b:10));
                }
                if (!string.IsNullOrWhiteSpace(report.reason)) p.List.Children.Add(Paragraph(report.reason, Warning));
                p.Scroll.ScrollToTop();
                count.Text = $"已选 {chosen.Length} 项   ·   将{verb} {affected.Length} 项";
                p.Actions.Children.Clear();
                var back = Button("返回选择", () => {
                    p.Header.Children.Remove(warning);
                    p.Header.Children.Remove(notice);
                    title.Text = "选择画廊项目";
                    tools.Visibility = Visibility.Visible;
                    p.List.Children.Clear();
                    p.List.Children.Add(selection);
                    p.Actions.Children.Clear();
                    p.Actions.Children.Add(actions);
                    Refresh();
                    p.Scroll.ScrollToVerticalOffset(offset);
                });
                var commit = Button("备份并" + verb, () => {
                    accept(new GallerySelection { fields = chosen.SelectMany(e => e.fields).ToArray(), relock = relock });
                    p.Close();
                }, "Primary");
                // A double-click on the first step must not also confirm the write.
                commit.PreviewMouseLeftButtonDown += (_,e) => { if (e.ClickCount > 1) e.Handled = true; };
                if (relock) commit.Background = commit.BorderBrush = Paint("DeleteFill");
                p.Actions.Children.Add(Button("取消", p.Close, "Plain"));
                p.Actions.Children.Add(Space(back, l:8));
                p.Actions.Children.Add(Space(commit, l:8));
                back.Focus();
            }
            return p;
        }
    }
}
