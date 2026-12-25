using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SaveManager
{
    partial class Manager
    {
        Popup OccupiedWindow(Slot source,Slot target)
        {
            var pair = new OccupiedDrop(source,target,a,b);
            bool conflict = source.State == Status.Conflict || target.State == Status.Conflict;
            var p = Dialog("目标位置已有存档",764,conflict ? 671 : 626,
                conflict ? "两处目录的进度不同。请先选择要使用的版本，再核对处理位置。" :
                "核对来源和目标。选择操作后，还可以在确认前查看文件清单。");
            SaveEntry from = source.State == Status.Conflict ? null : source.Best;
            SaveEntry to = target.State == Status.Conflict ? null : target.Best;
            var checks = new Dictionary<Shelf,CheckBox>();
            var note = Paragraph("",Muted,13);
            var preview = Columns(-1,45,-1);
            var options = Columns(-1,12,-1);
            bool updating = false;

            Button Option(string name,string glyph,string title,string detail,string color,bool swap)
            {
                var words = new StackPanel();
                words.Children.Add(Text(title,16,color,true));
                words.Children.Add(Space(Text(detail,13,Muted),t:4));
                var line = new DockPanel();
                line.Children.Add(Space(Icon(glyph,color,21),r:14));
                line.Children.Add(words);
                var button = Button(line,() => Submit(swap));
                button.Name = name;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Padding = new Thickness(16,13,10,13);
                return button;
            }
            var overwrite = Option("OverwriteChoice","\uE8C8","覆盖目标",
                $"用 {source.Id} 覆盖 {target.Id}，保留来源", Warning,false);
            var exchange = Option("SwapChoice","\uE8AB","交换位置",
                $"对调 {source.Id} 和 {target.Id} 的进度",Accent,true);

            Shelf[] Selected() => checks.Where(k => k.Value.IsChecked == true).Select(k => k.Key).ToArray();

            void Submit(bool swap)
            {
                if (writing || scanning != null || !slots.Contains(source) || !slots.Contains(target)) return;
                try
                {
                    var plan = pair.Plan(swap,from,to,Selected());
                    CommitOccupied(p,pair,swap,plan);
                }
                catch (InvalidOperationException e) { note.Text = e.Message; }
            }

            string Validate(bool swap,Button button)
            {
                try
                {
                    pair.Plan(swap,from,to,Selected());
                    button.IsEnabled = true;
                    button.ToolTip = null;
                    return null;
                }
                catch (InvalidOperationException e)
                {
                    button.IsEnabled = false;
                    button.ToolTip = e.Message;
                    ToolTipService.SetShowOnDisabled(button,true);
                    return e.Message;
                }
            }

            void Update(bool reset)
            {
                if (updating) return;
                updating = true;
                if (reset)
                {
                    foreach (var item in checks)
                    {
                        var reason = pair.Restriction(item.Key,from,to,false);
                        item.Value.IsEnabled = reason == null;
                        item.Value.IsChecked = reason == null && pair.Restriction(item.Key,from,to,true) == null;
                        item.Value.ToolTip = (reason != null ? reason + "\n" : "") + item.Key.Path;
                    }
                }
                var overwriteError = Validate(false,overwrite);
                var swapError = Validate(true,exchange);
                bool partial = checks.Values.Any(c => c.IsChecked != true);
                bool missing = Selected().Any(s => !s.Files.ContainsKey(source.Name) || !s.Files.ContainsKey(target.Name));
                note.Text = overwriteError ?? (swapError != null ? "暂时无法交换。" + swapError : partial ?
                    "只改动勾选的位置。其他位置的进度会保留，游戏中仍可能显示旧进度。" :
                    missing ? "部分位置缺少副本。请在下一步核对将新增和替换的文件。" : "所选位置的两格进度都已核对。");
                note.Foreground = Paint(overwriteError != null || swapError != null || partial ? Warning : Muted);
                updating = false;
            }

            Border Side(Slot slot,bool origin)
            {
                var column = new StackPanel();
                var heading = new DockPanel();
                var badge = Badge(slot.State);
                DockPanel.SetDock(badge,Dock.Right);
                heading.Children.Add(badge);
                heading.Children.Add(Space(Box(Text(origin ? "来源" : "目标",12,origin ? Accent : Warning,true),
                    origin ? Lilac : WarningFill,5,new Thickness(8,3,8,3)),r:9));
                heading.Children.Add(Text(slot.Title,15,Ink,true));
                column.Children.Add(heading);
                var content = new StackPanel();
                void Render(SaveEntry data)
                {
                    content.Children.Clear();
                    if (data == null)
                    {
                        var blank = Text("请先选择存档版本",14,Muted);
                        blank.HorizontalAlignment = HorizontalAlignment.Center;
                        var frame = Box(blank,"FieldFill",6);
                        frame.Height = 168;
                        content.Children.Add(frame);
                        return;
                    }
                    var picture = Cover(data.Path,data.Hash,p.Win,260);
                    picture.Width = double.NaN;
                    picture.SizeChanged += (_,e) => {
                        if (e.WidthChanged && e.NewSize.Width > 0) picture.Height = Math.Round(e.NewSize.Width*9/16);
                    };
                    picture.HorizontalAlignment = HorizontalAlignment.Stretch;
                    content.Children.Add(picture);
                    content.Children.Add(Space(Text(Date(data,true),14,Ink,true),t:8));
                    string caption = string.IsNullOrWhiteSpace(data.SaveName) ? data.GameVersion : data.SaveName;
                    var info = Space(Text(caption,12,Muted),t:3);
                    info.ToolTip = data.Path;
                    content.Children.Add(info);
                }
                if (slot.State == Status.Conflict)
                {
                    var versions = new ComboBox { Height = 33, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
                    versions.Items.Add(new ComboBoxItem { Content = "选择要使用的进度…",IsEnabled = false });
                    versions.Items.Add(new ComboBoxItem { Content = "A   " + a.Kind + "   ·   " + Date(slot.A,true),Tag = slot.A });
                    versions.Items.Add(new ComboBoxItem { Content = "B   " + b.Kind + "   ·   " + Date(slot.B,true),Tag = slot.B });
                    versions.SelectedIndex = 0;
                    versions.SelectionChanged += (_,__) => {
                        var entry = (versions.SelectedItem as ComboBoxItem)?.Tag as SaveEntry;
                        if (origin) from = entry; else to = entry;
                        Render(entry);
                        Update(true);
                    };
                    column.Children.Add(Space(versions,t:8));
                }
                else if (conflict)
                {
                    var status = Text(slot.State == Status.Equal ? "两处进度相同" : slot.A == null ? "使用目录 B 的进度" : "使用目录 A 的进度",13,Muted);
                    status.Height = 33;
                    column.Children.Add(Space(status,t:8));
                }
                Render(origin ? from : to);
                column.Children.Add(Space(content,t:10));
                return Surface(column,12);
            }

            In(preview,0,Side(source,true));
            var arrow = Icon("\uE72A",Muted,20);
            arrow.HorizontalAlignment = HorizontalAlignment.Center;
            In(preview,1,arrow);
            In(preview,2,Side(target,false));
            p.List.Children.Add(preview);
            var scope = new WrapPanel();
            scope.Children.Add(Space(Text("处理位置",13,Ink,true),r:18,b:6));
            foreach (var shelf in pair.Locations)
            {
                string label = (shelf == a || shelf == a.Mirror ? "A" : "B") + "  " + shelf.Kind;
                var check = new CheckBox { Content = label, VerticalContentAlignment = VerticalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
                ToolTipService.SetShowOnDisabled(check,true);
                check.Checked += (_,__) => Update(false);
                check.Unchecked += (_,__) => Update(false);
                checks.Add(shelf,check);
                scope.Children.Add(Space(check,r:16,b:6));
            }
            p.List.Children.Add(Space(scope,t:17));
            p.List.Children.Add(Space(note,b:14));
            In(options,0,overwrite);
            In(options,2,exchange);
            p.List.Children.Add(options);
            p.Bottom.Children.Add(Text("操作前自动备份，可在「备份记录」中撤销。",13,Muted));
            p.Actions.Children.Add(Button("取消",p.Close));
            Update(true);
            return p;
        }

        async void CommitOccupied(Popup p,OccupiedDrop pair,bool swap,SlotChanges plan)
        {
            string op = swap ? "交换" : "覆盖";
            string title = game.Name + "   ·   " + op + "   " + pair.Source.Id + (swap ? " ↔ " : " → ") + pair.Target.Id;
            string detail = swap ? $"将 {pair.Source.Title} 和 {pair.Target.Title} 的进度对调，两份进度都会保留。" :
                $"用 {pair.Source.Title} 的进度替换 {pair.Target.Title}。来源不变，目标原件会备份。";
            var targets = plan.Files.Select(f => Path.GetDirectoryName(f.To)).Distinct(Library.IgnoreCase).ToArray();
            var involved = pair.Involved(plan);
            string files = string.Join("\n\n",plan.Files.GroupBy(f => Path.GetDirectoryName(f.To),Library.IgnoreCase)
                .Select(group => group.Key + "\n" + string.Join("\n",group.Select(f =>
                    (f.TargetHash == null ? "新增  " : "替换  ") + Path.GetFileName(f.To) + "    ←    " + Path.GetFileName(f.From)))));
            string note = detail + $"\n将改动 {targets.Length} 个位置，新增 {plan.Added} 份，替换 {plan.Replaced} 份。";
            if (pair.Target.Kind != SlotKind.Manual || swap && pair.Source.Kind != SlotKind.Manual)
                note += "\n自动、快速或退出存档可能被游戏再次写入。";
            if (pair.Locations.Length != targets.Length) note += "\n未选中的位置保持原样。";
            note += "\n请先退出游戏。确认后会自动备份，可在「备份记录」撤销。\n\n" +
                "进度来源\n" + string.Join("\n",plan.Files.Select(f => f.From).Distinct(Library.IgnoreCase)) +
                "\n\n写入位置\n" + files;
            if (!ConfirmDrop(p.Win,op,title,note) || scanning != null || writing ||
                !slots.Contains(pair.Source) || !slots.Contains(pair.Target)) return;
            p.Close();
            await Write(() => {
                PairGuard.Verify(involved,pair.Source.Name,pair.Target.Name);
                if (swap) sync.SwapSlots(plan.Files,title);
                else sync.OverwriteSlots(plan.Files,title);
            },swap ? "已交换两格存档，可在「备份记录」中撤销。" : "已覆盖目标存档，来源已保留。可在「备份记录」中撤销。",
                targets);
        }
    }
}
