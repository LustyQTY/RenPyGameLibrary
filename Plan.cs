using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;

namespace SaveManager
{
    partial class Manager
    {
        sealed class Choice
        {
            public Slot Slot;
            public ComboBox Control;
            public Direction Direction => Control.IsEnabled && Control.SelectedValue is Direction value ? value : Direction.Skip;
        }

        Popup PlanWindow(Shelf source = null, Shelf target = null, string label = null)
        {
            bool restore = source != null;
            var a = source ?? this.a;
            var b = target ?? this.b;
            var selected = restore ? Library.Compare(a,b).Where(s => s.A != null).ToList() : slots;
            var p = Dialog(restore ? "恢复存档" : "同步存档",990,725,restore ?
                "从只读副本 A 恢复到 B。默认只补缺失，覆盖冲突需主动选择。B 的其他存档会保留。" :
                "这里列出两个目录的全部差异，不受主界面筛选影响。默认只补缺失。点击槽位可对照截图。");
            var paths = new StackPanel();
            foreach (var s in new[] { a,b })
            {
                var row = new DockPanel();
                row.Children.Add(Space(Text(s == a ? "A" : "B",14,s == a ? Accent : Teal,true),r:12));
                row.Children.Add(Paragraph((s.IsSnapshot ? label + "   ·   " : "") + s.Path,Ink,12));
                paths.Children.Add(Space(row,b:2));
            }
            p.Header.Children.Add(Space(Surface(paths,10),t:10,b:10));
            var strategies = new WrapPanel();
            p.Header.Children.Add(strategies);
            var summary = Text("",13,Ink,true);
            var choices = new List<Choice>();
            var apply = Button("核对并同步",() => {
                try
                {
                    var plan = choices.Where(c => c.Direction != Direction.Skip)
                        .Select(c => c.Slot.Plan(c.Direction,a,b)).ToList();
                    Approve(p,plan,a,b,label);
                }
                catch (Exception e) { MessageBox.Show(p.Win,e.Message,"无法生成清单"); }
            },"Primary");
            bool bulk = false;
            void Count()
            {
                if (bulk) return;
                int n = choices.Count(c => c.Direction != Direction.Skip);
                int replace = choices.Count(c => c.Direction != Direction.Skip && c.Slot.State == Status.Conflict);
                int skip = choices.Count - n;
                summary.Text = $"新增 {n-replace}   ·   覆盖 {replace}   ·   跳过 {skip}";
                apply.IsEnabled = n > 0;
                apply.Content = (restore ? "核对并恢复" : "核对并同步") + $"  {n} 项";
            }
            void Strategy(string caption, Mode? mode, string tip)
            {
                var button = Button(caption, () => {
                    bulk = true;
                    foreach (var choice in choices)
                        choice.Control.SelectedValue = choice.Control.IsEnabled && mode.HasValue ? choice.Slot.Choose(mode.Value) : Direction.Skip;
                    bulk = false;
                    Count();
                });
                button.ToolTip = tip;
                button.FontSize = 13;
                strategies.Children.Add(Space(button,r:8,b:2));
            }
            Strategy("仅补缺失", Mode.Missing,"补齐缺失的槽位，跳过冲突");
            if (!restore) Strategy("优先较新", Mode.Newest,"双向补齐。冲突时只比较同一时间来源，同一秒或来源不同会跳过");
            Strategy(restore ? "全部恢复到 B" : "只从 A 到 B", Mode.FromA,"用 A 的存档覆盖 B 中的冲突，不删除 B 独有的存档");
            if (!restore) Strategy("只从 B 到 A", Mode.FromB,"用 B 的存档覆盖 A 中的冲突，不删除 A 独有的存档");
            Strategy("全部跳过",null,"先清空清单，再逐项指定方向");
            var manual = new CheckBox { Content = "仅手动档", VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center, FontSize = 13, ToolTip = "开启后仅处理手动槽位，自动、快速和其他类型全部跳过" };
            manual.Checked += (_,__) => UpdateManual();
            manual.Unchecked += (_,__) => UpdateManual();
            void UpdateManual()
            {
                bulk = true;
                foreach (var c in choices)
                {
                    bool enabled = c.Slot.CanCopy && (manual.IsChecked != true || c.Slot.Kind == SlotKind.Manual);
                    c.Control.IsEnabled = enabled;
                    if (!enabled) c.Control.SelectedValue = Direction.Skip;
                }
                bulk = false;
                Count();
            }
            strategies.Children.Add(Space(manual,l:6));
            var head = Columns(-1.1,-1.25,-1.25,136);
            int j = 0;
            foreach (string word in new[]{ "槽位", "A  保存时间", "B  保存时间", "复制方向" })
                In(head,j++,Text(word,12,Muted,true));
            p.Header.Children.Add(Space(head,12,14,33,-8));
            foreach (var group in selected.Where(s => s.Different).GroupBy(s => s.Kind))
            {
                p.List.Children.Add(SectionHeading(group.Key,group.Count()));
                foreach (var slot in group)
                {
                    var line = Columns(-1.1,-1.25,-1.25,136);
                    var cellTitle = new StackPanel();
                    cellTitle.Children.Add(Text(slot.Title,14,TypeStyle(slot.Kind).color,true));
                    var badge = Badge(slot.State);
                    badge.HorizontalAlignment = HorizontalAlignment.Left;
                    cellTitle.Children.Add(Space(badge,t:4));
                    var info = Button(cellTitle, () => {
                        var details = DetailWindow(slot,a,b);
                        details.Win.Owner = p.Win;
                        details.Show();
                    },"Plain");
                    info.HorizontalContentAlignment = HorizontalAlignment.Left;
                    info.Padding = new Thickness(0,2,6,2);
                    info.ToolTip = "查看两边的截图和详情";
                    In(line,0,info);
                    StackPanel Cell(SaveEntry e)
                    {
                        var cell = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                        cell.Children.Add(Text(e == null ? "缺失" : Date(e,true),13,e == null ? Muted : Ink));
                        if (e != null)
                        {
                            string v = e.GameVersion.Length == 0 ? "" : e.GameVersion + "  ·  ";
                            cell.Children.Add(Space(Text(v + (e.HasEmbeddedTime ? "存档时间" : "修改时间"),12,Muted),t:5));
                        }
                        return cell;
                    }
                    In(line,1,Cell(slot.A));
                    In(line,2,Cell(slot.B));
                    var combo = new ComboBox { Height = 33, VerticalAlignment = VerticalAlignment.Center,
                        FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, SelectedValuePath = "Tag", IsEnabled = slot.CanCopy };
                    combo.Items.Add(new ComboBoxItem { Content = "跳过", Tag = Direction.Skip });
                    if (slot.A != null) combo.Items.Add(new ComboBoxItem { Content = "A  →  B", Tag = Direction.ToB });
                    if (!restore && slot.B != null) combo.Items.Add(new ComboBoxItem { Content = "B  →  A", Tag = Direction.ToA });
                    combo.PreviewMouseWheel += (_,e) => {
                        if (combo.IsDropDownOpen) return;
                        e.Handled = true;
                        p.Scroll.ScrollToVerticalOffset(p.Scroll.VerticalOffset - e.Delta);
                    };
                    combo.SelectedValue = slot.Choose(Mode.Missing);
                    combo.SelectionChanged += (_, __) => Count();
                    In(line,3,combo);
                    choices.Add(new Choice {Slot = slot, Control = combo});
                    p.List.Children.Add(Space(Surface(line,10),r:5,b:7));
                }
            }
            if (!choices.Any())
                p.List.Children.Add(Surface(Paragraph("目标中的这些槽位与副本完全一致，无需恢复。")));
            Count();
            p.Bottom.Children.Add(summary);
            p.Actions.Children.Add(Button("取消",p.Close));
            p.Actions.Children.Add(Space(apply,10));
            return p;
        }

        void Plan() => PlanWindow().Show();
        static bool Confirm(Window owner, string title, string message) =>
            MessageBox.Show(owner,message,title,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No) == MessageBoxResult.Yes;

        async void Approve(Popup p, IReadOnlyList<CopyItem> items, Shelf a, Shelf b, string label = null)
        {
            if (items.Count == 0) return;
            int toA = items.Count(x => Library.IgnoreCase.Equals(Path.GetDirectoryName(x.To),a.Path));
            int replace = items.Count(x => x.TargetHash != null);
            string directions = (items.Count > toA ? $"A → B   {items.Count - toA} 份\n" : "") +
                                (toA > 0 ? $"B → A   {toA} 份\n" : "");
            string note = (a.IsSnapshot ? "恢复来源   " + label + "\n" : "") + $"A   {a.Path}\nB   {b.Path}\n\n" + directions +
                $"\n新增 {items.Count-replace} 份，覆盖 {replace} 份。写入前会自动备份。\n\n";
            if (string.IsNullOrEmpty(a.Where.SaveId) || !Library.IgnoreCase.Equals(a.Where.SaveId,b.Where.SaveId))
                note += $"无法核实目录标识相同。请确认「{a.Title}」和「{b.Title}」属于同一款游戏。\n";
            if (game?.Season > 0 && !a.IsSnapshot)
                note += "不同季可能共用系统存档，游戏标识相同也不能保证剧情兼容。\n";
            note += "跨版本存档可能无法读取。请先退出游戏，确认目录、版本及复制方向无误后再继续。";
            if (!Confirm(p.Win,a.IsSnapshot ? "确认将副本恢复到 B？" : "确认同步这些存档？",note)) return;
            p.Close();
            string action = a.IsSnapshot ? "恢复" : "同步";
            string title = (a.IsSnapshot ? "恢复 · " + label : game.Name) + $"   ·   新增 {items.Count-replace} 份，覆盖 {replace} 份";
            var targets = items.Select(i => Path.GetDirectoryName(i.To));
            await Write(() => sync.Apply(items,title),$"已{action} {items.Count} 个槽位。可在「备份记录」中撤销。",targets);
        }

        async Task Write(Action operation, string message, IEnumerable<string> targets)
        {
            if (writing || scanning != null) return;
            writing = true;
            Busy("正在处理存档");
            bool success = false;
            try
            {
                var roots = GameActivity.AffectedRoots(ComparableShelves,targets).ToArray();
                await Task.Run(() => { GameActivity.Check(roots); operation(); });
                success = true;
            }
            catch (Exception ex) { Error(ex); }
            finally { writing = false; Busy(null); }
            await Scan();
            if (success) Toast(message);
        }
    }
}
