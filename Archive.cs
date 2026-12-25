using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;

namespace SaveManager
{
    partial class Manager
    {
        static TextBox Field(string value) => new TextBox { Text = value, VerticalContentAlignment = VerticalAlignment.Center,
            BorderBrush = Paint("FieldLine"), BorderThickness = new Thickness(1), Background = Paint(Paper),
            Padding = new Thickness(10,6,10,6), FontSize = 14, Height = 37, MaxLength = 80 };

        Popup NameWindow(SaveEntry favorite, out TextBox name)
        {
            bool single = favorite != null;
            int count = single ? 1 : a.Files.Count + (b?.Files.Count ?? 0);
            var p = Dialog(single ? "收藏这份进度" : "创建存档快照",635,425,
                single ? "单独保存当前进度。即使游戏覆盖这个槽位，仍可从「收藏与快照」找回。" :
                "备份当前选定位置的全部 .save，包括同一槽位在两处的不同进度。请等游戏保存完成后再创建。");
            string suggestion = single ? (string.IsNullOrWhiteSpace(favorite.SaveName) ?
                new Slot {Name = Path.GetFileName(favorite.Path)}.Title + "  ·  " + Date(favorite) : favorite.SaveName) :
                game.Name + "  ·  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            name = Field(suggestion.Substring(0,Math.Min(80,suggestion.Length)));
            p.List.Children.Add(Text(single ? "收藏名称" : "快照名称",13,Muted,true));
            p.List.Children.Add(Space(name,t:6,b:13));
            var info = new StackPanel();
            foreach (var s in new[] {a,b}.Where(x => x != null && (!single || x.Files.ContainsValue(favorite))))
            {
                if (!single && s.Files.Count == 0) continue;
                var row = new DockPanel();
                row.Children.Add(Space(Tag(s == a ? "A" : "B"), r:10));
                row.Children.Add(Paragraph(single ? favorite.Path : s.Path,Ink,12));
                info.Children.Add(Space(row,t:2,b:4));
            }
            p.List.Children.Add(Surface(info,10));
            long size = single ? favorite.Size : a.Files.Values.Sum(f => f.Size) + (b?.Files.Values.Sum(f => f.Size) ?? 0L);
            p.Bottom.Children.Add(Text($"{count} 份文件    ·    {size / 1048576d:0.00} MB",13,Muted));
            p.Actions.Children.Add(Button("取消",p.Close));
            var field = name;
            var save = Button(single ? "保存收藏" : "保存快照",() => p.Win.DialogResult = true,"Primary");
            save.IsEnabled = field.Text.Trim().Length != 0;
            field.TextChanged += (_,__) => save.IsEnabled = field.Text.Trim().Length != 0;
            p.Win.ContentRendered += (_,__) => { field.Focus(); field.SelectAll(); };
            p.Actions.Children.Add(Space(save,10));
            return p;
        }

        async void CreateSnapshot(SaveEntry favorite = null, Popup parent = null)
        {
            if (writing || scanning != null || game == null) return;
            var p = NameWindow(favorite,out var input);
            p.Win.Owner = parent?.Win ?? Window;
            if (p.Win.ShowDialog() != true) return;
            string name = input.Text.Trim();
            string title = game.Name;
            var left = a;
            var right = b;
            if (favorite != null) title = left.Files.ContainsValue(favorite) ? left.Title : right.Title;
            parent?.Close();
            writing = true;
            Busy(favorite == null ? "正在创建存档快照" : "正在收藏这份进度");
            try
            {
                await Task.Run(() => snapshots.Create(title,name,left,right,favorite));
                Toast("已保存「" + name + "」，可在左侧「收藏与快照」查看。");
            }
            catch (Exception ex) { Error(ex); }
            finally { writing = false; Busy(null); }
        }

        // The thumbnail is decoded only once a row is shown, with at most three
        // decoders active across the archive and game gallery.
        Border Cover(string path,string hash,Window owner,int width)
        {
            var caption = Text("暂无预览",12,Muted);
            caption.HorizontalAlignment = HorizontalAlignment.Center;
            var picture = Box(caption,"Placeholder",6);
            picture.Width = width;
            picture.Height = Math.Round(width * 9d / 16);
            picture.VerticalAlignment = VerticalAlignment.Center;
            bool loaded = false;
            picture.Loaded += async (_,__) => {
                if (loaded) return;
                loaded = true;
                await decoders.WaitAsync();
                try
                {
                    if (!owner.IsVisible || !picture.IsLoaded) return;
                    var image = await Task.Run(() => SaveReader.Preview(path,width * 2,hash));
                    if (image == null || !owner.IsVisible || !picture.IsLoaded) return;
                    picture.Child = null;
                    picture.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                }
                finally { decoders.Release(); }
            };
            return picture;
        }

        Popup ArchiveWindow(List<Snapshot> items,List<Snapshot> removed=null)
        {
            var p=Dialog("收藏与快照",900,690,"收藏和路线档可以写入指定页和格。查看快照可按原文件名恢复，移除记录不会改动游戏进度。");
            removed??=snapshots.List(true);
            var tools=new DockPanel();
            var search=Field("");
            search.Name="ArchiveSearch";
            System.Windows.Automation.AutomationProperties.SetName(search,"搜索游戏、名称或槽位");
            search.ToolTip="搜索游戏、记录名称、版本或槽位  ·  Ctrl + F";
            search.Padding=new Thickness(11,6,32,6);
            var searchBox=new Grid { Width=229 };
            var hint=Text("搜索游戏、名称或槽位",13,Muted);
            hint.IsHitTestVisible=false;
            var clear=Button(Icon("\uE711",Muted,12),()=>{search.Clear();search.Focus();},"Plain");
            clear.HorizontalAlignment=HorizontalAlignment.Right;
            clear.Width=31;
            clear.MinHeight=28;
            clear.Height=30;
            clear.Padding=new Thickness(0);
            clear.Name="ArchiveClear";
            clear.ToolTip="清空搜索";
            System.Windows.Automation.AutomationProperties.SetName(clear,"清空搜索");
            searchBox.Children.Add(search);
            searchBox.Children.Add(Space(hint,l:12));
            searchBox.Children.Add(Space(clear,r:3));
            DockPanel.SetDock(searchBox,Dock.Right);
            tools.Children.Add(searchBox);
            var filters=Row();
            tools.Children.Add(filters);
            p.Header.Children.Add(Space(tools,t:14));
            int filter=0;
            bool busy=false;
            var tabNames=new[]{"全部","收藏","快照","路线档","已移除"};
            var rows=new List<(Snapshot Item,FrameworkElement Row,string Terms)>();
            var message=Text("",13,Muted);
            var undo=new Button {Content="撤销",Name="ArchiveUndo",Style=(Style)Window.Resources["Plain"],
                Foreground=Paint(Accent),Visibility=Visibility.Collapsed,ToolTip="撤销刚才的操作  ·  Ctrl + Z"};
            var footer=new DockPanel();
            DockPanel.SetDock(undo,Dock.Left);
            footer.Children.Add(Space(undo,r:4));
            footer.Children.Add(message);
            p.Bottom.Children.Add(footer);
            var reveal=Button("打开文件夹",()=>Reveal(filter==4 ? snapshots.RemovedRoot : snapshotRoot),"Plain");
            var refresh=new Button {Content="刷新",Style=(Style)Window.Resources["Plain"]};
            refresh.ToolTip="重新读取收藏与快照  ·  F5";
            p.Actions.Children.Add(refresh);
            p.Actions.Children.Add(reveal);
            p.Actions.Children.Add(Space(Button("完成",p.Close,"Primary"),l:8));
            var empty=new StackPanel { HorizontalAlignment=HorizontalAlignment.Center,MaxWidth=480 };
            var emptyTitle=Text("",17,Ink,true);
            emptyTitle.HorizontalAlignment=HorizontalAlignment.Center;
            var explanation=Paragraph("");
            explanation.TextAlignment=TextAlignment.Center;
            empty.Children.Add(emptyTitle);
            empty.Children.Add(Space(explanation,t:8,b:14));
            var reset=new Button {Content="查看全部"};
            reset.HorizontalAlignment=HorizontalAlignment.Center;
            reset.Name="ArchiveReset";
            empty.Children.Add(reset);
            Func<Snapshot> reverse=null;
            refresh.Click+=(_,__)=>Reload();
            reset.Click+=(_,__)=>{if(search.Text.Length!=0)search.Clear();else SelectTab(0);};
            void Notice(string text,string color=Muted)
            {
                message.Text=text;
                message.Foreground=Paint(color);
                message.ToolTip=text;
                undo.Visibility=Show(reverse!=null);
            }
            void Help()
            {
                if(reverse!=null)return;
                Notice(filter==4 ? "还原只放回列表。永久删除会清除副本。" :
                    filter==3 ? "这里是通过读档验证的路线存档。" : "移除的记录可以在「已移除」中找回。");
            }
            bool Match(Snapshot s,int i) => i==4 ? s.Removed : !s.Removed &&
                (i==0 || s.Problem==null && (i==1 && s.Favorite && !s.Generated || i==2 && !s.Favorite && !s.Generated || i==3 && s.Generated));
            void Filter(bool top=true)
            {
                string q=search.Text.Trim();
                hint.Visibility=Show(search.Text.Length==0);
                clear.Visibility=Show(search.Text.Length>0);
                int visible=0;
                foreach(var r in rows)
                {
                    bool show=Match(r.Item,filter) && r.Terms.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0;
                    r.Row.Visibility=Show(show);
                    if(show)visible++;
                }
                empty.Visibility=Show(visible==0);
                if(visible==0)
                {
                    bool searching=q.Length!=0;
                    emptyTitle.Text=searching ? "没有匹配的记录" :
                        new[]{"还没有收藏或快照","还没有收藏","还没有快照","还没有路线档","没有已移除的记录"}[filter];
                    explanation.Text=searching ? "换个关键词，或清空搜索后再看看。" :
                        new[]{"点击存档卡片收藏单份进度，或用「创建快照」保存整组存档。",
                            "打开存档卡片，点星标即可收藏这份进度。","在游戏页面点「创建快照」，保存当前所选位置的全部进度。",
                            "通过「路线存档」生成并验证的存档会出现在这里。","取消收藏或移除快照后，可以在这里还原。"}[filter];
                    reset.Content=searching ? "清空搜索" : "查看全部";
                    reset.Visibility=Show(searching || filter!=0 && items.Count>0);
                }
                for(int i=0;i<filters.Children.Count;i++)
                {
                    var button=(Button)filters.Children[i];
                    button.Background=i==filter ? Paint(Lilac) : Brushes.Transparent;
                    button.Foreground=Paint(i==filter ? Accent : Muted);
                    button.Content=tabNames[i]+"  "+(i==4 ? removed.Count : items.Count(s=>Match(s,i)));
                }
                reveal.IsEnabled=Directory.Exists(filter==4 ? snapshots.RemovedRoot : snapshotRoot);
                if(top)p.Scroll.ScrollToTop();
            }
            void SelectTab(int value)
            {
                bool changed=(value==4)!=(filter==4);
                filter=value;
                if(changed)Render();
                else Filter();
                Help();
            }
            for(int i=0;i<tabNames.Length;i++)
            {
                int value=i;
                var button=Button(tabNames[i],()=>SelectTab(value),"Plain");
                button.Name="ArchiveTab"+i;
                button.FontSize=13;
                button.Padding=new Thickness(10,6,10,6);
                if(i==1)button.ToolTip="从存档详情主动收藏的进度";
                if(i==3)button.ToolTip="经读档验证后自动收藏的路线存档";
                if(i==4)button.ToolTip="恢复或永久删除已移除的副本";
                filters.Children.Add(Space(button,r:3));
            }

            search.TextChanged+=(_,__)=>Filter();
            void SetBusy(bool value)
            {
                busy=value;
                p.Header.IsEnabled=p.List.IsEnabled=p.Bottom.IsEnabled=!value;
            }
            p.Win.Closing+=(_,e)=>{if(busy)e.Cancel=true;};
            async void Reload()
            {
                if(busy)return;
                SetBusy(true);
                try
                {
                    var data=await Task.Run(()=>(snapshots.List(),snapshots.List(true)));
                    (items,removed)=data;
                    reverse=null;
                    Render();
                    Help();
                }
                catch(Exception ex){Notice("刷新失败，"+ex.Message,Danger);}
                finally{SetBusy(false);}
            }
            async void Change(Func<Snapshot> action,string done,Func<Snapshot,Func<Snapshot>> inverse=null,bool delete=false)
            {
                if(busy)return;
                SetBusy(true);
                double offset=p.Scroll.VerticalOffset;
                try
                {
                    Notice("正在核对副本…");
                    var next=await Task.Run(action);
                    items.RemoveAll(x=>x.Id==next.Id);
                    removed.RemoveAll(x=>x.Id==next.Id);
                    if(!delete) (next.Removed ? removed : items).Add(next);
                    reverse=inverse?.Invoke(next);
                    Render();
                    p.Scroll.ScrollToVerticalOffset(offset);
                    Notice(done,Success);
                }
                catch(Exception ex)
                {
                    reverse=null;
                    Notice("操作未完成，请刷新后重试。",Danger);
                    MessageBox.Show(p.Win,ex.Message,"操作未完成",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
                finally{SetBusy(false);}
            }
            undo.Click+=(_,__)=>{if(reverse!=null)Change(reverse,"已撤销上一步操作。");};
            void Rename(Snapshot item)
            {
                string label=EditArchiveName(p.Win,item);
                if(label!=null)Change(()=>snapshots.Rename(item,label),"已重命名为「"+label+"」。",
                    next=>()=>snapshots.Rename(next,item.Label));
            }
            void Move(Snapshot item)
            {
                if(!item.Removed && !ConfirmRemoval(p.Win,item))return;
                Change(()=>snapshots.SetRemoved(item,!item.Removed),
                    item.Removed ? "已放回「"+RecordKind(item)+"」，游戏进度未改动。" :
                    "已移至「已移除」，游戏进度未改动。",next=>()=>snapshots.SetRemoved(next,item.Removed));
            }
            void PermanentlyDelete(Snapshot item)
            {
                if(!item.Removed || !ConfirmRemoval(p.Win,item))return;
                Change(()=>{snapshots.DeleteRemoved(item);return item;},
                    "已永久删除所选副本，游戏进度未改动。",delete:true);
            }
            void Render()
            {
                rows.Clear();
                p.List.Children.Clear();
                foreach(var item in (filter==4 ? removed : items).OrderByDescending(r=>r.RemovedAt).ThenByDescending(r=>r.UtcTicks))
                {
                    var row=new DockPanel();
                    string terms=item.Game+" "+item.Label+" "+item.Problem;
                    try
                    {
                        if(item.Problem!=null)throw new InvalidDataException(item.Problem);
                        var first=item.Parts[0];
                        terms+=" "+string.Join(" ",item.Parts.Select(s=>s.Version+" "+string.Join(" ",s.Files.Keys)));
                        if(item.Favorite)terms+=" "+new Slot{Name=first.Cover}.Title.Replace("  "," ");
                        var picture=Cover(ArchiveCover(item),first.Files[first.Cover],p.Win,120);
                        row.Children.Add(Space(picture,r:14));
                        var actions=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
                        DockPanel.SetDock(actions,Dock.Right);
                        if(item.Removed)
                        {
                            var restore=Button(RestoreTitle(item),()=>Move(item));
                            restore.Name="ArchiveRestore";
                            restore.ToolTip="放回列表，不写入游戏目录";
                            actions.Children.Add(restore);
                        }
                        else foreach(var part in item.Parts)
                        {
                            string tag=item.Favorite ? item.Generated ? "查看路线档" : "查看收藏" : $"查看 {part.Side}  ·  {part.Files.Count} 份";
                            var view=Button(tag,()=>OpenPart(p,item,part));
                            view.ToolTip=part.OriginalPath;
                            view.FontSize=13;
                            view.MinWidth=106;
                            view.MinHeight=32;
                            view.Padding=new Thickness(10,5,10,5);
                            actions.Children.Add(Space(view,t:2,b:2));
                        }
                        if(SnapshotStore.SingleSave(item))
                        {
                            var write=Button("写入游戏档位",()=>WriteArchive(p,item),"Primary");
                            write.Name="ArchiveWrite";
                            write.ToolTip="选择手动档的页码和格号，保留这份副本";
                            write.FontSize=13;
                            write.MinHeight=32;
                            write.Padding=new Thickness(10,5,10,5);
                            actions.Children.Add(Space(write,t:2,b:2));
                        }
                        row.Children.Add(actions);
                        var manage=Row();
                        DockPanel.SetDock(manage,Dock.Right);
                        void Tool(string label,string id,Action invoke,string tip,string color=Muted)
                        {
                            var button=Button(label,invoke,"Plain");
                            button.Name="Archive"+id;
                            button.FontSize=13;
                            button.Foreground=Paint(color);
                            button.Padding=new Thickness(8,6,8,6);
                            button.ToolTip=tip;
                            manage.Children.Add(button);
                        }
                        if(item.Removed)Tool("永久删除","Delete",()=>PermanentlyDelete(item),"删除这份副本，不能撤销",Danger);
                        else
                        {
                            Tool("重命名","Rename",()=>Rename(item),"修改记录的显示名称");
                            Tool(RemoveTitle(item),"Remove",()=>Move(item),"移至「已移除」，不会删除游戏存档");
                        }
                        row.Children.Add(Space(manage,r:10));
                        var info=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
                        var name=Text(item.Label,16,Ink,true);
                        name.ToolTip=item.Label;
                        info.Children.Add(name);
                        var kind=(item.Favorite ? "★  " : "")+RecordKind(item)+"   ·   "+item.Game;
                        var text=Text(kind,13,item.Favorite ? Warning : Accent,true);
                        text.ToolTip=kind;
                        info.Children.Add(Space(text,t:5));
                        var files=item.Favorite ? new Slot{Name=first.Cover}.Title : item.Parts.Sum(s=>s.Files.Count)+" 份存档";
                        string when=item.RemovedAt.HasValue ? item.RemovedAt.Value.ToString("yyyy-MM-dd HH:mm")+" 移除" :
                            item.LocalTime.ToString("yyyy-MM-dd HH:mm");
                        string line=when+"    ·    "+files;
                        var sub=Text(line,12,Muted);
                        sub.ToolTip=RecordInfo(item);
                        info.Children.Add(Space(sub,t:5));
                        row.Children.Add(Space(info,r:7));
                    }
                    catch(Exception ex)
                    {
                        row.Children.Clear();
                        row.Children.Add(Paragraph(ex.Message,Danger));
                    }
                    var card=Space(Surface(row,13),b:10,r:5);
                    card.Tag=item;
                    p.List.Children.Add(card);
                    rows.Add((item,card,terms));
                }
                p.List.Children.Add(Space(empty,t:58));
                Filter();
            }
            p.Win.PreviewKeyDown+=(_,e)=>{
                if(busy){e.Handled=true;return;}
                if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.F){search.Focus();search.SelectAll();}
                else if(e.Key==Key.Escape && search.Text.Length!=0)search.Clear();
                else if(e.Key==Key.F5)Reload();
                else if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.Z && !search.IsKeyboardFocusWithin && reverse!=null)
                    Change(reverse,"已撤销上一步操作。");
                else return;
                e.Handled=true;
            };
            Render();
            Help();
            return p;
        }

        async void Archive()
        {
            if (writing || scanning != null) return;
            try
            {
                Btn("Archive").IsEnabled=false;
                var result=await Task.Run(()=>(snapshots.List(),snapshots.List(true)));
                if(Window.IsVisible && Window.IsEnabled && !writing && scanning==null &&
                    !Window.OwnedWindows.Cast<Window>().Any(w=>w.IsVisible))
                    ArchiveWindow(result.Item1,result.Item2).Show();
            }
            catch (Exception ex) { if(Window.IsVisible)Error(ex); }
            finally { Btn("Archive").IsEnabled=true; }
        }

        async void OpenPart(Popup parent,Snapshot item,SnapshotPart part)
        {
            if (!parent.Win.IsEnabled) return;
            parent.Win.IsEnabled = false;
            Shelf copy;
            try { copy = await Task.Run(() => snapshots.Open(item,part)); }
            catch (Exception ex)
            {
                if (parent.Win.IsVisible)
                {
                    parent.Win.IsEnabled = true;
                    MessageBox.Show(parent.Win,ex.Message,"无法验证这份副本",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
                return;
            }
            if (!parent.Win.IsVisible) return;
            parent.Win.IsEnabled = true;
            var content = ContentsWindow(item,part,copy,parent);
            content.Win.Owner = parent.Win;
            content.Show();
        }

        Popup ContentsWindow(Snapshot item,SnapshotPart part,Shelf copy,Popup parent)
        {
            var p = Dialog(item.Label,835,675,part.Generated ? $"路线存档    ·    {part.Version}    ·    {part.OriginalPath}" : $"原位置 {part.Side}    ·    {part.OriginalPath}");
            var destinations = AllShelves.Where(s => !s.IsSnapshot && s.Problem == null)
                .Where(s => !part.Generated || (part.GameRoot != null && Library.IgnoreCase.Equals(s.Where.GameRoot,part.GameRoot))
                    || (!part.LocalOnly && !part.CustomPath && Library.IgnoreCase.Equals(s.Key,copy.Key)
                    && (s.Where.GameRoot == null || s.Where.Version == part.Version)))
                .OrderByDescending(s => Library.IgnoreCase.Equals(part.OriginalPath,s.Path))
                .ThenByDescending(s => Library.IgnoreCase.Equals(s.Key,copy.Key)).ThenBy(s => s.Title).ToList();
            var target = new ComboBox { Height = 37, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 300 };
            target.Items.Add(new ComboBoxItem { Content = destinations.Any() ? "按原文件名恢复时，请在这里选择目录…" : "请先在主窗口添加游戏目录", IsEnabled = false });
            foreach (var s in destinations)
            {
                string caption = (Library.IgnoreCase.Equals(part.OriginalPath,s.Path) ? "原位置   ·   " : "") + s.Title + "   /   " + s.Caption + "   /   " + s.Path;
                target.Items.Add(new ComboBoxItem { Content = caption, Tag = s, ToolTip = s.Path });
            }
            target.SelectedIndex = 0;
            p.Header.Children.Add(Space(target,t:12));
            var choose = Button("核对恢复清单",() => {
                if (!((target.SelectedItem as ComboBoxItem)?.Tag is Shelf location)) return;
                p.Close();
                parent.Close();
                PlanWindow(copy,location,item.Game + " · " + item.Label).Show();
            },SnapshotStore.SingleSave(item) ? null : "Primary");
            choose.IsEnabled = false;
            target.SelectionChanged += (_,__) => choose.IsEnabled = target.SelectedIndex > 0;
            foreach (var group in Library.Compare(copy,null).GroupBy(s => s.Kind))
            {
                p.List.Children.Add(SectionHeading(group.Key,group.Count()));
                foreach (var slot in group)
                {
                    var e = slot.A;
                    var row = new DockPanel();
                    row.Children.Add(Space(Cover(e.Path,e.Hash,p.Win,142),r:15));
                    var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    stack.Children.Add(Text(slot.Title + "     " + e.SaveName,15,Ink,true));
                    stack.Children.Add(Space(Text(Date(e,true) + (e.GameVersion.Length > 0 ? "   ·   " + e.GameVersion : ""),13,Muted),t:6));
                    stack.Children.Add(Space(Text(slot.Name,12,Muted),t:4));
                    row.Children.Add(stack);
                    var button = Button(row,() => {
                        var details = DetailWindow(slot,copy);
                        details.Win.Owner = p.Win;
                        details.Show();
                    });
                    button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    p.List.Children.Add(Space(button,b:7,r:5));
                }
            }
            var folder = Button("打开副本文件夹",() => Reveal(copy.Path),"Plain");
            folder.HorizontalAlignment = HorizontalAlignment.Left;
            p.Bottom.Children.Add(folder);
            p.Actions.Children.Add(Button("返回",p.Close));
            p.Actions.Children.Add(Space(choose,10));
            if (SnapshotStore.SingleSave(item))
            {
                var write=Button("写入游戏档位",()=>WriteArchive(p,item,true),"Primary");
                write.Name="ArchiveWrite";
                write.ToolTip="直接选择页码和格号，无需先选恢复目录";
                p.Actions.Children.Add(Space(write,10));
            }
            return p;
        }
    }
}
