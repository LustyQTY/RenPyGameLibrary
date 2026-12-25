using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace SaveManager
{
    // Shared review and commit path for newly generated saves and archived copies.
    internal sealed partial class RouteInstall
    {
        static readonly StringComparer Same = Library.IgnoreCase;
        readonly GameLaunch install;
        readonly string appRoot, id;
        readonly bool localOnly;
        readonly HashSet<(int Page,int Cell)> used = new HashSet<(int,int)>();
        readonly string[] paths;
        internal readonly Shelf[] Targets;
        internal readonly Slot Source;
        internal readonly SlotLayout Layout;

        internal RouteInstall(GameLaunch launch, Shelf copy, string app)
            : this(launch,copy,app,null,null,null) { }

        RouteInstall(GameLaunch launch, Shelf copy, string app, SnapshotStore store, Snapshot record, ArchiveTarget target)
        {
            install = launch;
            appRoot = app;
            archive = store;
            saved = record;
            destination = target;
            var where = install?.Shelf?.Where;
            if ((target?.Original == null && (where?.GameRoot == null || !Same.Equals(where.Path,Path.Combine(install.Root,"game","saves")))) ||
                copy?.IsSnapshot != true || copy.Files.Count != 1 || copy.Problem != null)
                throw new InvalidOperationException("请先选择这份进度对应的游戏版本。");
            id = Archived ? target.Id : copy.Where.SaveId;
            if (copy.CustomPath) throw new IOException("游戏使用自定义存档目录，请手动核对位置。");
            localOnly = copy.LocalOnly || (Archived && string.IsNullOrWhiteSpace(id));
            if (!localOnly && !string.IsNullOrWhiteSpace(where?.SaveId) && !Same.Equals(where.SaveId,id))
                throw new InvalidOperationException("游戏标识和存档不匹配。");
            var pair = copy.Files.Single();
            Source = new Slot { Name = pair.Key, A = pair.Value };
            if (!SlotEditor.Numbered(Source) || ((!Archived || saved.Generated) && Source.Kind != SlotKind.Manual) ||
                !Same.Equals(Source.A.Path,Path.Combine(copy.Path,Source.Name)) ||
                !string.IsNullOrEmpty(Source.A.Error) || string.IsNullOrEmpty(Source.A.Hash))
                throw new InvalidOperationException("这份进度使用非标准档名，请在预览中按原文件名恢复。");
            Layout = SlotLayout.Inspect(install?.Root);
            if (Layout.Custom) throw new InvalidOperationException("该版本使用自定义编号，请在预览中按原文件名恢复。");
            var locations = Locations().ToArray();
            var shelves = Library.Read(locations,null,CancellationToken.None,null).SelectMany(g => g.Shelves).ToArray();
            Targets = locations.Select(x => shelves.Single(s => Same.Equals(s.Path,x.Path)))
                .SelectMany(s => s.Mirror == null ? new[]{s} : new[]{s,s.Mirror}).ToArray();
            paths = Targets.Select(s => s.Path).ToArray();
            if (Targets.Any(s => s.Problem != null) || paths.Distinct(Same).Count() != paths.Length)
                throw new IOException("存档位置无法完整读取或存在冲突。请刷新后重试。");
            foreach (string name in Targets.SelectMany(s => s.Files.Keys))
            {
                var m = Regex.Match(name,@"\A([0-9]+)-([0-9]+)(?:-LT[0-9]+)?\.save\z",RegexOptions.IgnoreCase);
                if (m.Success && int.TryParse(m.Groups[1].Value,out int p) && int.TryParse(m.Groups[2].Value,out int n))
                    used.Add((p,n));
            }
        }

        internal bool Occupied(int page,int cell) => used.Contains((page,cell));

        internal (int Page,int Cell) FirstEmpty()
        {
            // For unknown layouts only suggest cells already evidenced by a save.
            int count = Layout.Size>0 ? Layout.Size : Math.Min(6,used.Select(x=>x.Cell).DefaultIfEmpty(1).Max());
            count = Math.Max(1,count);
            int i = 0;
            while (Occupied(i/count+1,i%count+1)) i++;
            return (i/count+1,i%count+1);
        }

        Location[] Locations()
        {
            var locations = (destination?.Original != null ? OriginalLocation(destination.Original)
                : Resolve(install,appRoot,id,localOnly,Archived)).ToArray();
            CheckPair(locations);
            return locations;
        }

        internal static IEnumerable<Location> Resolve(GameLaunch install,string appRoot,string id,bool localOnly,bool archived=false)
        {
            if ((!archived || install.Exe != null) && (!File.Exists(install.Exe) || !Same.Equals(Path.GetDirectoryName(install.Exe),install.Root)))
                throw new IOException("原游戏已移动，请重新选择游戏版本。");
            string local = install.Shelf.Path;
            SlotDirectory.Check(Path.GetDirectoryName(local),false);
            var live = Discovery.Find(null,new[]{Path.GetDirectoryName(local)},false,CancellationToken.None,null)
                .FirstOrDefault(x => Same.Equals(x.GameRoot,install.Root));
            if (live == null || (!localOnly && !string.IsNullOrEmpty(live.SaveId) && !Same.Equals(live.SaveId,id)) ||
                (archived && (!Same.Equals(live.SaveId,install.Shelf.Where.SaveId) || live.Version!=install.Shelf.Where.Version)) ||
                (!string.IsNullOrEmpty(install.Shelf.Where.SaveId) && !Same.Equals(live.SaveId,install.Shelf.Where.SaveId)) ||
                (!string.IsNullOrEmpty(install.Shelf.Where.Version) && live.Version != install.Shelf.Where.Version))
                throw new IOException("游戏版本或存档标识已变化，请刷新游戏库后重试。");
            if (SlotDirectory.Check(local,true)) SlotDirectory.Check(Path.Combine(local,"sync"),true);
            yield return new Location { Path=local,GameRoot=install.Root,SaveId=id };
            // A game without config.save_directory has only a local store.
            if (localOnly || string.IsNullOrWhiteSpace(id) || Same.Equals(id,local)) yield break;
            if (id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || id.Trim().TrimEnd('.') != id ||
                Regex.IsMatch(id,@"\A(?:(?:CON|NUL|PRN|AUX|COM\d|LPT\d)(?:\.|$)|(?:sync|tokens|backups|persistent)$)",RegexOptions.IgnoreCase))
                throw new IOException("无法安全确认系统存档目录，请用「预览与恢复」。");
            // Ren'Py uses the nearest portable data directory in preference to AppData.
            string parent = DataParent(install.Root,appRoot);
            string extra = Path.Combine(parent,id);
            if (SlotDirectory.Check(parent,true) && SlotDirectory.Check(extra,true))
                SlotDirectory.Check(Path.Combine(extra,"sync"),true);
            yield return new Location { Path=extra,SaveId=id,IsAppData=Same.Equals(parent,appRoot),IsPortable=!Same.Equals(parent,appRoot) };
        }

        internal SlotChanges Plan(int page,int position)
        {
            if (Layout.Size > 0 && position > Layout.Size)
                throw new InvalidOperationException($"此版本每页有 {Layout.Size} 格。");
            string name = SlotEditor.Name(Source.Name,page,position);
            var result = new SlotChanges { Destination=name };
            foreach (var shelf in Targets)
            {
                shelf.Files.TryGetValue(name,out var old);
                SlotEditor.Verify(shelf,old,name);
                if (old == null && EmptyTarget.Occupied(new[]{shelf},page,position))
                    throw new InvalidOperationException("目标格存在其他版本的存档，请先核对。");
                if (!Same.Equals(old?.Hash,Source.A.Hash))
                    result.Files.Add(new CopyItem { From=Source.A.Path, SourceHash=Source.A.Hash,
                        To=old?.Path ?? Path.Combine(shelf.Path,name), TargetHash=old?.Hash });
            }
            return result;
        }

        internal BackupInfo Commit(SyncEngine engine, int page,int position,string title,IEnumerable<string> relatedRoots)
        {
            using var guard = archive?.GuardWrite(saved);
            var plan = Plan(page,position);
            if (plan.Files.Count == 0) throw new InvalidOperationException("该格已有相同进度。");
            var current = Locations().SelectMany(where => Directory.Exists(Path.Combine(where.Path,"sync"))
                ? new[] { where.Path,Path.Combine(where.Path,"sync") } : new[] { where.Path });
            if (!paths.SequenceEqual(current,Same)) throw new IOException("存档位置已变化，请重新选择档位。");
            var layout = SlotLayout.Inspect(install?.Root);
            if (layout.Custom || layout.Size != Layout.Size) throw new IOException("游戏档位布局已变化，请重新选择。");
            // Check every matching filename, including aliases and the copies that appeared identical.
            var alias = new Regex($@"\A0*{page}-0*{position}(?:-LT[0-9]+)?\.save\z",RegexOptions.IgnoreCase);
            foreach (var shelf in Targets)
            {
                shelf.Files.TryGetValue(plan.Destination,out var old);
                bool missing = old != null;
                if (Directory.Exists(shelf.Path))
                    foreach (string path in Directory.EnumerateFileSystemEntries(shelf.Path,"*.save"))
                    {
                        if (!alias.IsMatch(Path.GetFileName(path))) continue;
                        if (!missing || !Same.Equals(path,old.Path) ||
                            (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                            !Same.Equals(SaveReader.Read(path).Hash,old.Hash))
                            throw new IOException("目标格已改变或存在其他副本，请重新核对。\n" + path);
                        missing = false;
                    }
                if (missing) throw new IOException("目标格已移走，请重新核对。\n" + old.Path);
            }
            GameActivity.Check(relatedRoots.Concat(new[]{install?.Root}).Where(r=>r!=null).Distinct(Same));
            return engine.EditSlots(plan.Files,title);
        }
    }


    partial class Manager
    {
        async void InstallRoute(Popup parent, GameLaunch install, Snapshot snapshot)
        {
            if (writing || scanning != null || !parent.Win.IsEnabled) return;
            try
            {
                if (running.Contains(install.Root)) throw new IOException("请完全退出游戏后再写入。");
                if (snapshot?.Parts?.Count != 1 || !snapshot.Parts[0].Generated ||
                    !AllShelves.Any(s => Library.IgnoreCase.Equals(s.Where.GameRoot,install.Root)))
                    throw new IOException("请确认游戏版本仍在游戏库中。");
                parent.Win.IsEnabled = false;
                RouteInstall route;
                try
                {
                    route = await Task.Run(() => new RouteInstall(install,snapshots.Open(snapshot,snapshot.Parts[0]),appRoot));
                }
                finally { parent.Win.IsEnabled = true; }
                if (!parent.Win.IsVisible) return;
                var p = InstallWindow(route,snapshot.Label);
                p.Win.Owner = parent.Win;
                p.Show();
            }
            catch (Exception ex)
            {
                if (parent.Win.IsVisible) MessageBox.Show(parent.Win,ex.Message,"无法写入档位",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }

        Popup InstallWindow(RouteInstall route,string label)
        {
            var p = Dialog("写入游戏档位",800,685,"只写入选中的手动档位，保留收藏。确认后将同步下列位置，可在「备份记录」中撤销此次写入。");
            var src = route.Source.A;
            var card = new DockPanel();
            card.Children.Add(Space(Cover(src.Path,src.Hash,p.Win,120),r:14));
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(Text(route.Archived ? "写入  ·  " + route.DestinationTitle : "新进度",15,Ink,true));
            string origin = route.Archived ? route.BackupLabel + "  ·  " + route.Source.Title +
                (string.IsNullOrWhiteSpace(route.SourceVersion) ? "" : "  ·  " + route.SourceVersion) + "    " : "";
            info.Children.Add(Space(Paragraph(origin+label,Muted,13),t:4));
            if (route.Caution.Length>0) info.Children.Add(Space(Paragraph(route.Caution,Warning,12),t:3));
            card.Children.Add(info);
            p.List.Children.Add(Space(Surface(card,12),b:13,r:5));

            var initial = route.Archived ? route.FirstEmpty() : default;
            var page = Field(route.Archived ? initial.Page.ToString() : route.Source.Id.Split('-')[0]);
            var cell = Field(route.Archived ? initial.Cell.ToString() : route.Source.Id.Split('-')[1]);
            page.Name="InstallPage";
            cell.Name="InstallCell";
            System.Windows.Automation.AutomationProperties.SetName(page,"页码");
            System.Windows.Automation.AutomationProperties.SetName(cell,"格号");
            page.Width = cell.Width = 78;
            page.TextAlignment = cell.TextAlignment = TextAlignment.Center;
            var empty = Button("找空位",() => {
                var next = route.FirstEmpty();
                page.Text = next.Page.ToString();
                cell.Text = next.Cell.ToString();
            });
            p.List.Children.Add(Space(Row(Text("写入第"),Space(page,l:8,r:8),Text("页"),Space(cell,l:12,r:8),
                Text("格"),Space(empty,l:16)),b:10));
            var cells = new WrapPanel();
            for (int i = 1; i <= (route.Layout.Size == 0 ? 6 : Math.Min(12,route.Layout.Size)); i++)
            {
                int pos = i;
                var button = Button(i.ToString(),() => cell.Text = pos.ToString());
                button.Tag = pos;
                button.Width = 83;
                button.Padding = new Thickness(3);
                cells.Children.Add(Space(button,r:6,b:5));
            }
            p.List.Children.Add(cells);
            string capacity = route.Layout.Size > 0 ? $"每页 {route.Layout.Size} 格" : "未识别每页格数，请按游戏实际布局填写";
            p.List.Children.Add(Space(Paragraph(capacity + "，可直接输入页码和格号。",Muted,12),b:11));
            var folders = new StackPanel();
            p.List.Children.Add(folders);
            var status = Paragraph("",Ink,13);
            status.VerticalAlignment = VerticalAlignment.Center;
            p.Bottom.Children.Add(Space(status,r:9));
            var back = Button("取消",p.Close);
            var write = Button("核对写入",() => {},"Primary");
            write.Name="InstallReview";
            p.Actions.Children.Add(back);
            p.Actions.Children.Add(Space(write,l:10));

            SlotChanges plan = null;
            int number = 0, position = 0;
            bool committing = false;
            void Update()
            {
                write.IsEnabled = false;
                plan = null;
                folders.Children.Clear();
                try
                {
                    number = SlotEditor.Number(page.Text.Trim());
                    position = SlotEditor.Number(cell.Text.Trim());
                    foreach (Button button in cells.Children)
                    {
                        int n = (int)button.Tag;
                        bool used = route.Occupied(number,n);
                        button.Background = Paint(n == position ? Lilac : Paper);
                        button.BorderBrush = Paint(n == position ? Accent : Line);
                        button.Content = Row(Text(n.ToString(),13,n == position ? Accent : Ink,true),
                            Space(Text(used ? "有档" : "空位",12,used ? Warning : Success),l:6));
                    }
                    plan = route.Plan(number,position);
                    foreach (var s in route.Targets)
                    {
                        s.Files.TryGetValue(plan.Destination,out var current);
                        bool same = Library.IgnoreCase.Equals(current?.Hash,src.Hash);
                        var box = new DockPanel();
                        if (current != null) box.Children.Add(Space(Cover(current.Path,current.Hash,p.Win,102),r:12));
                        var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                        string state = current == null ? "新增" : same ? "已相同" : "将覆盖   ·   " + Date(current,true);
                        var title = Row(Text(s.Kind,14,Ink,true),Space(Text(state,13,same ? Muted : current == null ? Success : Warning,true),l:14));
                        content.Children.Add(title);
                        content.Children.Add(Space(Paragraph(s.Path,Muted,12),t:4));
                        box.Children.Add(content);
                        folders.Children.Add(Space(Surface(box,10),r:5,b:6));
                    }
                    write.Content = plan.Replaced > 0 ? "核对覆盖" : "核对写入";
                    write.IsEnabled = plan.Files.Count != 0;
                    status.Text = write.IsEnabled ? $"手动 {number}-{position}    ·    新增 {plan.Added} 份    ·    覆盖 {plan.Replaced} 份" : "所有位置都已有相同进度。";
                    status.Foreground = Paint(plan.Replaced > 0 ? Warning : Ink);
                }
                catch (InvalidOperationException e) { status.Text = e.Message; status.Foreground = Paint(Warning); }
            }
            page.TextChanged += (_,__) => Update();
            cell.TextChanged += (_,__) => Update();
            p.Win.Closing += (_,e) => { if (committing) e.Cancel = true; };
            write.Click += async (_,__) => {
                if (committing || writing || scanning != null || plan == null || !write.IsEnabled) return;
                string slot = $"手动 {number}-{position}";
                string message = (route.Archived ? route.DestinationTitle + "\n" : "") + label + "\n\n" + slot + "   ·   " + plan.Destination + "\n\n" +
                    string.Join("\n",plan.Files.Select(f => (f.TargetHash == null ? "新增   " : "覆盖   ") + f.To)) +
                    "\n\n请完全退出游戏。写入前会备份，其他档位不变。";
                if (!ConfirmDrop(p.Win,plan.Replaced > 0 ? "覆盖" : "写入",slot,message)) return;
                if (writing || scanning != null) return;
                committing = writing = true;
                p.List.IsEnabled = back.IsEnabled = write.IsEnabled = false;
                status.Text = "正在检查目标并备份原档…";
                status.Foreground = Paint(Accent);
                try
                {
                    var paths = route.Targets.Select(s => s.Path);
                    var roots = GameActivity.AffectedRoots(ComparableShelves,paths).ToArray();
                    if (roots.Any(running.Contains)) throw new IOException("请完全退出游戏后再写入。");
                    await Task.Run(() => route.Commit(sync,number,position,route.BackupLabel+" · " + slot + " · " + label,roots));
                    route.Completed = true;
                    status.Text = "已写入" + slot + "，可在「备份记录」中撤销。";
                    status.Foreground = Paint(Success);
                }
                catch (Exception ex)
                {
                    status.Text = "未完成写入，请重新核对档位。";
                    status.Foreground = Paint(Warning);
                    MessageBox.Show(p.Win,ex.Message,"无法写入档位",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
                finally
                {
                    writing = false;
                    await Scan();
                    committing = false;
                    write.Visibility = Visibility.Collapsed;
                    back.Content = "关闭";
                    back.IsEnabled = true;
                }
            };
            Update();
            return p;
        }
    }
}
