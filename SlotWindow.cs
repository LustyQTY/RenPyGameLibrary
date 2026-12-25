using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SaveManager
{
    partial class Manager
    {
        ContextMenu SlotMenu(Slot slot)
        {
            var menu = new ContextMenu { Style = (Style)Window.Resources["SelectionMenu"], FontSize = 14, MinWidth = 184 };
            void Add(string title,string glyph,SlotAction action)
            {
                var item = new MenuItem { Header = title, Padding = new Thickness(10,7,14,7),
                    Foreground = Paint(action == SlotAction.Delete ? Danger : Ink),
                    Icon = Icon(glyph,action == SlotAction.Delete ? Danger : Accent),
                    IsEnabled = !slot.Incomplete && (action == SlotAction.Delete || SlotEditor.Numbered(slot)) };
                item.Click += (_,__) => OpenSlotEditor(slot,action);
                menu.Items.Add(item);
            }
            Add("复制到指定槽位…","\uE8C8",SlotAction.Copy);
            Add("移动到指定槽位…","\uE8DE",SlotAction.Move);
            menu.Items.Add(new Separator { Style = (Style)Window.Resources["MenuSeparator"] });
            Add("删除存档…","\uE74D",SlotAction.Delete);
            return menu;
        }

        void OpenSlotEditor(Slot slot, SlotAction action, Popup parent = null, (int Page,int Position)? dropped = null)
        {
            if (writing || scanning != null || !slots.Contains(slot)) return;
            var p = SlotWindow(slot,action,parent,dropped);
            if (parent != null) p.Win.Owner = parent.Win;
            p.Show();
        }

        static string ActionName(SlotAction action) => action == SlotAction.Move ? "移动" :
            action == SlotAction.Delete ? "删除" : "复制";

        bool ConfirmDrop(Window owner,string operation,string label,string message)
        {
            var review = Dialog("确认" + operation + "存档",680,530,label);
            review.Win.Owner = owner;
            review.List.Children.Add(Surface(Paragraph(message,Ink,13)));
            bool approved = false;
            review.Actions.Children.Add(Button("返回",review.Close));
            review.Actions.Children.Add(Space(Button("确认" + operation,() => {
                approved = true;
                review.Close();
            },"Primary"),l:10));
            review.Show();
            return approved;
        }

        async void CommitEdit(Popup p, Popup parent, Slot slot, SlotAction action, SlotChanges plan,
            (int Page,int Position)? dropped)
        {
            if (writing || scanning != null || !slots.Contains(slot)) return;
            var operation = ActionName(action);
            var label = operation + "  " + slot.Id + (plan.Destination == null ? "" : " → " +
                new Slot {Name = plan.Destination}.Id);
            var targets = plan.Files.Select(f => Path.GetDirectoryName(f.To)).Distinct(Library.IgnoreCase).ToList();
            var removal = plan.Files.Where(f => f.From == null).ToList();
            var source = plan.Files.FirstOrDefault(f => f.From != null)?.From;
            var message = game.Name + "    ·    " + label + "\n\n" + plan.Summary + "\n\n" +
                (source != null ? "来源文件\n" + source + "\n\n" : "") +
                string.Join("\n",plan.Files.Select(f => (f.From == null ? "删除  " : f.TargetHash == null ? "新增  " : "覆盖  ") + f.To)) +
                "\n\n请先退出游戏。写入前会备份，可在「备份记录」中撤销。";
            if (a != null && b != null && !Library.IgnoreCase.Equals(a.Key,b.Key))
                message += "\n两处目录的游戏标识不同，请再次核实。";
            if (removal.Count > 0 && new[] {a,b}.Concat(SlotEditor.Mirrors(a,b))
                .Any(s => s != null && s.Files.TryGetValue(slot.Name,out var e) &&
                    !removal.Any(d => Library.IgnoreCase.Equals(d.To,e.Path))))
                message += "\n仍有未选中的原槽副本，游戏可能继续显示原槽。";
            if (dropped.HasValue ? !ConfirmDrop(p.Win,operation,label,message) :
                !Confirm(p.Win,"确认" + operation + "存档？",message)) return;
            if (writing || scanning != null || !slots.Contains(slot)) return;
            var locations = new[] {a,b}.Concat(SlotEditor.Mirrors(a,b)).ToArray();
            p.Close();
            parent?.Close();
            string title = game.Name + "   ·   " + label;
            await Write(() => {
                if (dropped.HasValue) EmptyTarget.Verify(locations,dropped.Value.Page,dropped.Value.Position,plan);
                sync.EditSlots(plan.Files,title);
            },"已" + operation + "存档，可在「备份记录」中撤销。",targets);
        }

        Popup SlotWindow(Slot slot,SlotAction initial,Popup parent,(int Page,int Position)? dropped = null)
        {
            bool deleting = initial == SlotAction.Delete;
            bool drag = dropped.HasValue;
            var p = Dialog(drag ? $"放到第 {dropped.Value.Page} 页第 {dropped.Value.Position} 格" :
                deleting ? "删除存档" : "整理槽位",825,drag ? 660 : deleting ? 620 : 758,
                drag ? "选择复制或移动，并核对要处理的存档位置。只有确认后才会写入。" :
                deleting ? "只会删除勾选位置的这一个槽位。请同时核对引擎的 sync 副本，其他槽位和解锁记录会保留。" :
                "选择一份进度，填入目标页和格号。复制会保留原槽，移动会在写入成功后移除选中位置的原槽。");
            var (layoutA,layoutB) = SlotLayout.ForPair(a,b);
            int size = new[] {layoutA.Size,layoutB.Size}.Where(n => n > 0).DefaultIfEmpty(0).Min();
            var mirrors = SlotEditor.Mirrors(a,b);
            var locations = new[] {a,b}.Concat(mirrors).Where(s => s != null).ToArray();
            bool occupied = drag && EmptyTarget.Occupied(locations,dropped.Value.Page,dropped.Value.Position);
            var choices = new Dictionary<Shelf,CheckBox>();
            var state = new Dictionary<Shelf,TextBlock>();
            var inspect = new Dictionary<Shelf,Button>();
            bool validA = slot.A != null && string.IsNullOrEmpty(slot.A.Error);
            bool validB = slot.B != null && string.IsNullOrEmpty(slot.B.Error);
            bool fromA = validA && (!validB || slot.Best == slot.A);
            bool chosen = slot.State != Status.Conflict || deleting;
            var mode = initial;
            var action = Button("核对操作",() => { },"Primary");
            if (deleting) { action.Background = Paint("DeleteFill"); action.BorderBrush = Paint("DeleteFill"); }
            var summary = Paragraph("",Muted,13);
            var sourceButtons = new List<(Button Button,bool Left)>();
            var destinations = new WrapPanel();
            var page = Field("");
            var position = Field("");
            SlotChanges plan = null;
            var label = Text(slot.Title + "    ·    " + slot.Name,14,Ink,true);
            p.List.Children.Add(Space(label,b:9));
            var sources = b == null ? Columns(-1) : Columns(-1,10,-1);
            var copy = Button(drag ? "复制   ·   保留原槽" : "复制",() => {}, "Plain");
            var move = Button(drag ? "移动   ·   移除选中位置的原档" : "移动",() => {}, "Plain");
            bool ready = false;

            void Update()
            {
                if (!ready) return;
                plan = null;
                action.IsEnabled = false;
                string word = ActionName(mode);
                action.Content = "核对" + word;
                foreach (var item in sourceButtons)
                {
                    bool selected = !deleting && chosen && fromA == item.Left;
                    item.Button.Background = Paint(selected ? Lilac : Paper);
                    item.Button.BorderBrush = Paint(selected ? Accent : Line);
                }
                copy.Background = Paint(mode == SlotAction.Copy ? Lilac : Paper);
                move.Background = Paint(mode == SlotAction.Move ? Lilac : Paper);
                copy.Foreground = Paint(mode == SlotAction.Copy ? Accent : Muted);
                move.Foreground = Paint(mode == SlotAction.Move ? Accent : Muted);
                foreach (var t in state.Values) t.Text = "";
                foreach (var btn in inspect.Values) btn.Visibility = Visibility.Collapsed;
                try
                {
                    if (occupied) throw new InvalidOperationException("这里已有存档，请重新选择空位。");
                    int num = deleting ? 0 : dropped?.Page ?? SlotEditor.Number(page.Text.Trim());
                    int pos = deleting ? 0 : dropped?.Position ?? SlotEditor.Number(position.Text.Trim());
                    string file = deleting ? slot.Name : SlotEditor.Name(slot.Name,num,pos);
                    foreach (var entry in state)
                    {
                        bool enabled = choices[entry.Key].IsChecked == true;
                        entry.Key.Files.TryGetValue(file,out var existing);
                        inspect[entry.Key].Visibility = Show(existing != null);
                        inspect[entry.Key].Tag = file;
                        var t = entry.Value;
                        t.Foreground = Paint(!enabled ? Muted : existing == null ? Success : deleting ? Danger : Warning);
                        bool same = !deleting && existing != null && Library.IgnoreCase.Equals(existing.Hash,(fromA ? slot.A : slot.B)?.Hash);
                        t.Text = !enabled ? "不改动" : existing == null ? (deleting ? "无副本" : "空位") :
                            (deleting ? "删除  " : same ? "已相同  " : "将覆盖  ") + Date(existing);
                    }
                    foreach (Button btn in destinations.Children)
                    {
                        int n = (int)btn.Tag;
                        string key = SlotEditor.Name(slot.Name,num,n);
                        bool occupied = locations.Any(s => s.Files.ContainsKey(key));
                        bool current = Library.IgnoreCase.Equals(slot.Name,key);
                        btn.Background = Paint(n == pos ? Lilac : Paper);
                        btn.BorderBrush = Paint(n == pos ? Accent : Line);
                        btn.Content = Row(Text(n.ToString(),13,n == pos ? Accent : Ink,true),
                            Space(Text(current ? "原槽" : occupied ? "有档" : "空位",12,
                                occupied ? Warning : Success),l:7));
                    }
                    if (!chosen) throw new InvalidOperationException("原槽有两种进度，请点击上方要使用的那一份。");
                    bool Selected(Shelf s) => s != null && choices[s].IsChecked == true;
                    plan = SlotEditor.Plan(slot,a,b,mode,fromA,Selected(a),Selected(b),num,pos,layoutA,layoutB,mirrors.Where(Selected));
                    summary.Text = (deleting ? "" : $"目标 {num}-{pos}    ·    ") + plan.Summary;
                    summary.Foreground = Paint(plan.Replaced > 0 || deleting ? Warning : Ink);
                    action.IsEnabled = true;
                }
                catch (InvalidOperationException e) { summary.Text = e.Message; summary.Foreground = Paint(Warning); }
            }

            foreach (bool left in new[] {true,false})
            {
                var entry = left ? slot.A : slot.B;
                if (!left && b == null) continue;
                var cell = new DockPanel();
                if (entry != null) cell.Children.Add(Space(Cover(entry.Path,entry.Hash,p.Win,112),r:12));
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                words.Children.Add(Text((left ? "A   " : "B   ") + (left ? a : b).Kind,14,Ink,true));
                words.Children.Add(Space(Text(entry == null ? "无此存档" : Date(entry,true),13,Muted),t:4));
                if (entry != null)
                    words.Children.Add(Space(Text(!string.IsNullOrEmpty(entry.Error) ? "读取异常" :
                        string.IsNullOrWhiteSpace(entry.SaveName) ? entry.GameVersion : entry.SaveName,12,Muted),t:3));
                cell.Children.Add(words);
                var button = Button(cell,() => {
                    if (deleting) return;
                    fromA = left;
                    chosen = true;
                    if (slot.State == Status.Conflict)
                    {
                        choices[a].IsChecked = left;
                        choices[b].IsChecked = !left;
                        foreach (var m in mirrors)
                            choices[m].IsChecked = m == (left ? a : b).Mirror &&
                                (!m.Files.TryGetValue(slot.Name,out var old) || Library.IgnoreCase.Equals(old.Hash,entry.Hash));
                    }
                    Update();
                });
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.ToolTip = entry?.Path;
                button.IsEnabled = entry != null && (deleting || string.IsNullOrEmpty(entry.Error));
                button.IsHitTestVisible = !deleting;
                In(sources,left ? 0 : 2,button);
                sourceButtons.Add((button,left));
            }
            p.List.Children.Add(Space(sources,b:14));
            copy.Click += (_,__) => { mode = SlotAction.Copy; Update(); };
            move.Click += (_,__) => { mode = SlotAction.Move; Update(); };
            if (drag)
            {
                var actions = Columns(-1,10,-1);
                copy.MinHeight = move.MinHeight = 43;
                copy.BorderThickness = move.BorderThickness = new Thickness(1);
                copy.BorderBrush = move.BorderBrush = Paint(Line);
                In(actions,0,copy);
                In(actions,2,move);
                p.List.Children.Add(Space(actions,b:14));
            }
            else if (!deleting)
            {
                var suggestion = SlotEditor.Suggest(slot,size,locations);
                page.Text = suggestion.Page.ToString();
                position.Text = suggestion.Position.ToString();
                page.Width = position.Width = 68;
                page.TextAlignment = position.TextAlignment = TextAlignment.Center;
                page.TextChanged += (_,__) => Update();
                position.TextChanged += (_,__) => Update();
                var next = Button("找空位",() => { page.Text = suggestion.Page.ToString(); position.Text = suggestion.Position.ToString(); });
                var fields = Row(Box(Row(copy,move),Paper,7,new Thickness(2)),
                    Space(Text("第"),22,0,7),page,Space(Text("页"),7,0,16),position,Space(Text("格"),7,0,16),next);
                p.List.Children.Add(Space(fields,b:9));
                int count = size == 0 ? 6 : Math.Min(size,12);
                for (int n = 1; n <= count; n++)
                {
                    int pick = n;
                    var cell = Button(n.ToString(),() => position.Text = pick.ToString());
                    cell.Tag = n;
                    cell.Width = count > 8 ? 69 : 80;
                    cell.Padding = new Thickness(4);
                    cell.MinHeight = 32;
                    destinations.Children.Add(Space(cell,r:7,b:3));
                }
                p.List.Children.Add(destinations);
                p.List.Children.Add(Space(Paragraph(size > 0 ? $"识别到每页 {size} 格，可直接输入格号。" :
                    "未读到每页格数。上方为快捷输入，请按游戏实际页数和格号填写。",Muted,12),t:3,b:13));
            }

            p.List.Children.Add(Space(Text("要处理的位置",14,Ink,true),b:7));
            foreach (var s in locations)
            {
                s.Files.TryGetValue(slot.Name,out var old);
                string id = s == a ? "A" : s == b ? "B" : s == a.Mirror ? "A" : "B";
                bool sameGame = Library.IgnoreCase.Equals(s.Key,(fromA ? a : b ?? a).Key);
                bool match = old == null || Library.IgnoreCase.Equals(old.Hash,(fromA ? slot.A : slot.B)?.Hash);
                bool include = sameGame && slot.State != Status.Conflict && match;
                bool canUse = s.Problem == null && (!deleting || old != null) && (!deleting || string.IsNullOrEmpty(old?.Error));
                var check = new CheckBox { IsChecked = canUse && include, IsEnabled = canUse,
                    VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                    Content = id + "    " + s.Kind };
                check.Checked += (_,__) => Update();
                check.Unchecked += (_,__) => Update();
                var row = new DockPanel();
                var preview = Button("查看存档",() => {
                    string file = (string)inspect[s].Tag;
                    if (!s.Files.TryGetValue(file,out var value)) return;
                    var details = DetailWindow(new Slot { Name = file, A = value },s);
                    details.Win.Owner = p.Win;
                    details.Show();
                },"Plain");
                preview.FontSize = 12;
                preview.Padding = new Thickness(5,1,0,1);
                preview.MinHeight = 18;
                preview.Foreground = Paint(Accent);
                inspect.Add(s,preview);
                DockPanel.SetDock(preview,Dock.Right);
                row.Children.Add(Space(preview,l:8));
                var detail = Text("",13,Muted);
                DockPanel.SetDock(detail,Dock.Right);
                row.Children.Add(detail);
                row.Children.Add(check);
                var body = new StackPanel();
                body.Children.Add(row);
                var path = Text(s.Path,12,Muted);
                path.ToolTip = s.Path;
                body.Children.Add(Space(path,l:20,t:4));
                choices.Add(s,check);
                state.Add(s,detail);
                p.List.Children.Add(Space(Surface(body,10),r:5,b:7));
            }
            if (mirrors.Length > 0)
                p.List.Children.Add(Paragraph("Ren’Py 还可能从 sync 读取同名存档。保留其中一份时，原槽仍有可能在游戏里显示。"));
            p.Bottom.Children.Add(Space(summary,r:10));
            p.Actions.Children.Add(Button("取消",p.Close));
            action.Click += (_,__) => {
                Update();
                if (plan != null) CommitEdit(p,parent,slot,mode,plan,dropped);
            };
            p.Actions.Children.Add(Space(action,l:10));
            ready = true;
            Update();
            return p;
        }
    }
}
