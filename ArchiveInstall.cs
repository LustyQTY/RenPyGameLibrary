using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace SaveManager
{
    public sealed partial class SnapshotStore
    {
        internal static bool SingleSave(Snapshot item) => item?.Favorite == true && !item.Removed &&
            item.Problem == null && item.Parts?.Count == 1 && item.Parts[0]?.Files?.Count == 1;

        internal Snapshot ForWrite(Snapshot item)
        {
            if (!SingleSave(item)) throw new InvalidOperationException("请从收藏或路线档中选择一份有效的进度。");
            var live = Current(item);
            if (!SingleSave(live)) throw new InvalidOperationException("这条记录已变化，请刷新后重试。");
            if (live.Parts[0].CustomPath) throw new InvalidOperationException("游戏使用自定义存档目录，请在预览中手动核对恢复位置。");
            return live;
        }

        // Keep the selected revision in place until the backup and copy finish.
        internal IDisposable GuardWrite(Snapshot item)
        {
            var guard = Lock(item);
            try
            {
                var live = ForWrite(item);
                Open(live,live.Parts[0]);
                return guard;
            }
            catch { guard.Dispose(); throw; }
        }
    }

    internal sealed class ArchiveTarget
    {
        internal GameLaunch Install;
        internal Shelf Original;
        internal string Id;
        internal bool SamePlace;
        internal SaveEntry LocalProof, SharedProof;
        internal Shelf Shelf => Install?.Shelf ?? Original;
        internal string Title => Shelf.Title + (string.IsNullOrWhiteSpace(Shelf.Version) ? "" : "  ·  " + Shelf.Version);
    }

    internal sealed partial class RouteInstall
    {
        readonly SnapshotStore archive;
        readonly Snapshot saved;
        readonly ArchiveTarget destination;
        internal bool Archived => saved != null;
        internal string BackupLabel => Archived && !saved.Generated ? "收藏存档" : "路线存档";
        internal string DestinationTitle => Archived ? destination.Title : null;
        internal bool Completed { get; set; }
        internal string SourceVersion => Source.A.GameVersion?.Length > 0 ? Source.A.GameVersion : saved?.Parts[0].Version;
        internal string Caution
        {
            get
            {
                if (!Archived) return "";
                var notes = new List<string>();
                if (destination.Original != null) notes.Add("只写入已找到的原存档目录和已有的 sync 副本。");
                else if (localOnly) notes.Add("仅写入游戏本地目录和已有的 sync 副本。");
                if (!string.IsNullOrWhiteSpace(SourceVersion) && !string.IsNullOrWhiteSpace(install?.Shelf.Where.Version) &&
                    !Same.Equals(SourceVersion,install.Shelf.Where.Version))
                    notes.Add("存档和游戏版本不同，请确认读档兼容性。");
                return string.Join(" ",notes);
            }
        }

        static string DataParent(string root,string app)
        {
            for (; root != null; root = Path.GetDirectoryName(root))
            {
                string candidate = Path.Combine(root,"Ren'Py Data");
                if (Directory.Exists(candidate)) return candidate;
            }
            return app;
        }

        static IEnumerable<Location> OriginalLocation(Shelf shelf)
        {
            SlotDirectory.Check(shelf.Path,false);
            SlotDirectory.Check(Path.Combine(shelf.Path,"sync"),true);
            yield return shelf.Where;
        }

        static IEnumerable<SaveEntry> Entries(Shelf s) => new[]{s,s.Mirror}.Where(x=>x!=null && x.Problem==null)
            .SelectMany(x=>x.Files.Values).Where(f=>string.IsNullOrEmpty(f.Error) && !string.IsNullOrEmpty(f.Hash));

        void CheckPair(Location[] locations)
        {
            if (destination?.SharedProof==null) return;
            bool Valid(Location where,SaveEntry entry)
            {
                string parent=Path.GetDirectoryName(entry.Path);
                return (Same.Equals(parent,where.Path) || Same.Equals(parent,Path.Combine(where.Path,"sync"))) &&
                    File.Exists(entry.Path) && Same.Equals(entry.Hash,SaveReader.Read(entry.Path).Hash);
            }
            if (locations.Length!=2 || !Valid(locations[0],destination.LocalProof) || !Valid(locations[1],destination.SharedProof))
                throw new IOException("用于匹配这两个目录的存档已变化，请刷新游戏库后重试。");
        }

        // Index paths are only match criteria. Build destinations exclusively from the
        // live library. Shelf.Key can be guessed from a title and is not an ID.
        internal static List<ArchiveTarget> Choices(Snapshot item,string app,IEnumerable<Shelf> library)
        {
            if (!SnapshotStore.SingleSave(item)) return new List<ArchiveTarget>();
            var part = item.Parts[0];
            if (part.CustomPath) return new List<ArchiveTarget>();
            var shelves = library.Where(s=>!s.IsSnapshot && !s.IsSync).GroupBy(s=>s.Path,Same).Select(g=>g.First()).ToList();
            bool AtOriginal(Shelf s) => !part.Generated && !string.IsNullOrWhiteSpace(part.OriginalPath) &&
                (Same.Equals(part.OriginalPath,s.Path) || Same.Equals(part.OriginalPath,s.Mirror?.Path));
            bool hasId = !string.IsNullOrWhiteSpace(part.SaveId);
            var targets = new List<ArchiveTarget>();
            foreach (var shelf in shelves.Where(s=>s.Where.GameRoot!=null))
            {
                var loc = shelf.Where;
                bool same = part.Generated ? Same.Equals(part.GameRoot,loc.GameRoot) : AtOriginal(shelf);
                if (part.LocalOnly && !same) continue;
                string currentId = loc.SaveId;
                SaveEntry localProof=null, sharedProof=null;
                if (!part.LocalOnly && string.IsNullOrWhiteSpace(currentId) && (same || hasId))
                {
                    // Packed projects may lack readable options.rpy. An existing pair
                    // with common content can identify its data folder without guessing.
                    var hashes = Entries(shelf).ToLookup(f=>f.Hash,Same);
                    if (hashes.Count != 0)
                    {
                        var parent = DataParent(loc.GameRoot,app);
                        var pairs = shelves.Where(s => (s.Where.IsAppData || s.Where.IsPortable) && s.Problem==null &&
                            Same.Equals(Path.GetDirectoryName(s.Path),parent) && !string.IsNullOrWhiteSpace(s.Where.SaveId) &&
                            Same.Equals(Path.GetFileName(s.Path),s.Where.SaveId) && Entries(s).Any(f=>hashes.Contains(f.Hash))).ToList();
                        if (pairs.Count==1)
                        {
                            currentId = pairs[0].Where.SaveId;
                            sharedProof=Entries(pairs[0]).First(f=>hashes.Contains(f.Hash));
                            localProof=hashes[sharedProof.Hash].First();
                        }
                    }
                }
                bool sameId = hasId && Same.Equals(currentId,part.SaveId);
                if (!same && !sameId) continue;
                if (hasId && !string.IsNullOrWhiteSpace(currentId) && !sameId &&
                    !(part.LocalOnly && same && Same.Equals(part.SaveId,shelf.Path))) continue;
                var launch = new GameLaunch { Shelf=shelf, Exe=loc.Launchers.FirstOrDefault(File.Exists) ?? loc.Launchers.FirstOrDefault() };
                targets.Add(new ArchiveTarget { Install=launch,Id=currentId,SamePlace=same,
                    LocalProof=localProof,SharedProof=sharedProof });
            }
            // Ordinary favorites may predate game discovery and belong to a standalone
            // save directory. Only its exact, still-scanned original can be offered.
            if (targets.Count==0 && !part.Generated)
            {
                var original = shelves.SingleOrDefault(s=>s.Where.GameRoot==null && AtOriginal(s) &&
                    (!hasId || Same.Equals(s.Where.SaveId,part.SaveId)) && Directory.Exists(s.Path));
                if (original != null)
                    targets.Add(new ArchiveTarget { Original=original,Id=original.Where.SaveId,SamePlace=true });
            }
            return targets.OrderByDescending(x=>x.SamePlace).ThenBy(x=>x.Title).ThenBy(x=>x.Shelf.Path).ToList();
        }

        internal static RouteInstall FromArchive(GameLaunch install,SnapshotStore store,Snapshot snapshot,string appRoot,IEnumerable<Shelf> shelves)
        {
            var live = store.ForWrite(snapshot);
            var target = Choices(live,appRoot,shelves).SingleOrDefault(t=>install==null ? t.Original!=null :
                t.Install!=null && Same.Equals(t.Install.Root,install.Root) && Same.Equals(t.Install.Shelf.Path,install.Shelf.Path));
            if (target==null) throw new InvalidOperationException("没有找到匹配的版本。请添加原游戏目录并刷新游戏库，再重新选择。");
            var copy = store.Open(live,live.Parts[0]);
            return new RouteInstall(target.Install,copy,appRoot,store,live,target);
        }
    }

    partial class Manager
    {
        ArchiveTarget ChooseArchiveTarget(Window owner,Snapshot item,List<ArchiveTarget> targets)
        {
            if (targets.Count==0) throw new InvalidOperationException("未找到匹配的游戏。请先添加原游戏目录并刷新游戏库，或打开这份记录，按原文件名恢复。");
            if (targets.Count==1) return targets[0];
            var p = Dialog("选择游戏版本",735,505,
                "这份进度匹配多个版本，请按安装目录选择。共用的系统存档可能会被其他版本读取。");
            p.Win.Owner=owner;
            p.List.Children.Add(Space(Paragraph(item.Label + "    ·    " + item.Game,Ink),b:12));
            ArchiveTarget chosen=null;
            foreach (var target in targets)
            {
                var panel = new StackPanel();
                panel.Children.Add(Text((target.SamePlace ? "原版本    ·    " : "") + target.Title,15,Ink,true));
                panel.Children.Add(Space(Paragraph(target.Install.Root,Muted,13),t:5));
                var button=Button(panel,()=>{chosen=target;p.Close();});
                button.Name="ChooseArchiveGame";
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Padding=new Thickness(14,10,14,10);
                p.List.Children.Add(Space(button,r:5,b:8));
            }
            p.Actions.Children.Add(Button("取消",p.Close));
            p.Show();
            return chosen;
        }

        async void WriteArchive(Popup parent,Snapshot item,bool preview=false)
        {
            if (writing || scanning!=null || !parent.Win.IsEnabled) return;
            try
            {
                var shelves=AllShelves.ToArray();
                async Task<T> Load<T>(Func<T> work)
                {
                    parent.Win.IsEnabled=false;
                    try { return await Task.Run(work); }
                    finally { parent.Win.IsEnabled=true; }
                }
                var targets=await Load(()=>RouteInstall.Choices(snapshots.ForWrite(item),appRoot,shelves));
                if (!parent.Win.IsVisible) return;
                var selected=ChooseArchiveTarget(parent.Win,item,targets);
                if (selected==null || !parent.Win.IsVisible) return;
                if (selected.Install!=null && running.Contains(selected.Install.Root))
                    throw new IOException("请完全退出游戏后再写入。");
                var route=await Load(()=>RouteInstall.FromArchive(selected.Install,snapshots,item,appRoot,shelves));
                if (!parent.Win.IsVisible) return;
                var p=InstallWindow(route,item.Label);
                p.Win.Owner=parent.Win;
                p.Show();
                // The old restore picker holds pre-write inventories. Reopen it from
                // the archive after a successful write instead of offering stale data.
                if (preview && route.Completed && parent.Win.IsVisible) parent.Close();
            }
            catch (Exception ex)
            {
                if (parent.Win.IsVisible) MessageBox.Show(parent.Win,ex.Message,"无法写入档位",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }
    }
}
