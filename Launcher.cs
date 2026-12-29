using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace SaveManager
{
    internal sealed class GameLaunch
    {
        internal Shelf Shelf;
        internal string Exe;
        internal string Root => Shelf.Where.GameRoot;
        internal string Name => Path.GetFileName(Exe);

        internal static List<GameLaunch> Choices(IEnumerable<Shelf> shelves) =>
            shelves.Where(s => s?.Where.GameRoot != null && !s.IsSnapshot && !s.IsSync)
                .SelectMany(s => s.Where.Launchers.Select(exe => new GameLaunch { Shelf = s, Exe = exe }))
                .GroupBy(x => x.Exe,Library.IgnoreCase).Select(g => g.First()).ToList();

        internal static GameLaunch Best(List<GameLaunch> list, string saved)
        {
            if (!string.IsNullOrEmpty(saved)) return list.FirstOrDefault(c => Library.IgnoreCase.Equals(c.Exe,saved));
            if (list.Count == 0) return null;
            // A -32 or -64 companion is an alternative build of the same installation.
            string Identity(GameLaunch l) => Regex.Replace(l.Exe,@"-(32|64)\.exe$",".exe",RegexOptions.IgnoreCase);
            return list.All(c => Library.IgnoreCase.Equals(Identity(c),Identity(list[0]))) ? list[0] : null;
        }

        internal Process Start(bool hidden = false)
        {
            if (string.IsNullOrEmpty(Root) || !File.Exists(Exe) || !Path.IsPathRooted(Exe) ||
                !Library.IgnoreCase.Equals(Path.GetDirectoryName(Exe),Root) ||
                !Library.IgnoreCase.Equals(Path.GetExtension(Exe),".exe") ||
                !Discovery.FindLaunchers(Root).Contains(Exe,Library.IgnoreCase))
                throw new IOException("该启动程序已移动或无法再识别。请刷新后重新选择版本。");
            GameActivity.Check(new[] {Root});
            var info = new ProcessStartInfo {
                FileName = Exe, WorkingDirectory = Root, UseShellExecute = true,
                WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
            };
            return Process.Start(info) ?? throw new IOException("启动失败，请检查游戏目录和 EXE 文件。");
        }
    }

    partial class Manager
    {
        readonly HashSet<string> discovered = new HashSet<string>(Library.IgnoreCase);
        readonly HashSet<string> running = new HashSet<string>(Library.IgnoreCase);
        CancellationTokenSource exploring;
        static bool Launchable(Game g) => g.Shelves.Any(s => s.Where.Launchers.Length > 0);
        string ScanSummary() => $"发现 {games.Count} 款游戏，其中 {games.Count(Launchable)} 款可启动，另有 {games.Count(g => !Launchable(g))} 款仅找到存档。";

        async Task SearchGames()
        {
            if (exploring != null || writing || scanning != null) return;
            var cts = exploring = new CancellationTokenSource();
            var token = cts.Token;
            var extra = prefs.Roots.ToArray();
            Txt("ScanLabel").Text = "正在查找游戏  ·  停止";
            Txt("ScanGlyph").Text = "\uE71A";
            try
            {
                var locations = await Task.Run(() => Discovery.Find(appRoot,
                    defaultRoots().Concat(extra),true,token,null,extra),token);
                while (writing || scanning != null || slotDrag != null || Window.OwnedWindows.Cast<Window>().Any(w => w.IsVisible))
                    await Task.Delay(400,token);
                token.ThrowIfCancellationRequested();
                if (!Window.IsVisible) return;
                var known = new HashSet<string>(AllShelves.Select(s => s.Path),Library.IgnoreCase);
                int added = 0;
                foreach (var loc in locations)
                {
                    if (known.Contains(loc.Path)) continue;
                    var root = loc.IsPortable ? loc.Path : loc.GameRoot;
                    if (root != null && discovered.Add(root)) added++;
                }
                if (added > 0)
                {
                    await Scan();
                    Toast($"磁盘扫描额外找到了 {added} 处游戏位置。");
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Toast("磁盘扫描未完成。" + e.Message); }
            finally
            {
                exploring = null;
                cts.Dispose();
                Txt("ScanLabel").Text = "扫描游戏";
                Txt("ScanGlyph").Text = "\uE773";
            }
        }

        List<GameLaunch> LaunchChoices() => GameLaunch.Choices(game.Season > 0 ? game.Shelves :
            game.Shelves.Concat(new[] {a,b}));

        string SavedLauncher(Game item)
        {
            if (prefs.Launchers.TryGetValue(item.PreferenceKey,out string saved)) return saved;
            // Only adopt the old group preference when the EXE belongs to this season.
            if (item.Season > 0 && prefs.Launchers.TryGetValue(item.Key,out var legacy) &&
                item.Shelves.Any(s => s.Where.Launchers.Contains(legacy,Library.IgnoreCase))) return legacy;
            return null;
        }
        GameLaunch CurrentLauncher()
        {
            var list = LaunchChoices();
            string saved = SavedLauncher(game);
            // A manually linked location for another game ID is opt-in.
            if (string.IsNullOrEmpty(saved)) list = list.Where(x => Library.IgnoreCase.Equals(x.Shelf.Key,game.Key)).ToList();
            return GameLaunch.Best(list,saved);
        }

        void ShowLauncher()
        {
            if (game == null) return;
            var current = CurrentLauncher();
            bool active = current != null && running.Contains(current.Root);
            Txt("LaunchLabel").Text = active ? "运行中" : current != null ? "启动游戏" :
                LaunchChoices().Count > 0 ? "选择版本" : "定位游戏";
            Txt("LaunchGlyph").Text = current == null ? "\uE8B7" : "\uE768";
            Btn("Launch").IsEnabled = !active;
            Btn("Launch").ToolTip = current?.Exe ?? "确认游戏所在目录和版本后启动";
            ToolTipService.SetShowOnDisabled(Btn("Launch"),true);
        }

        void LaunchCurrent()
        {
            if (game == null || scanning != null || writing) return;
            var item = CurrentLauncher();
            if (item == null) ChooseLaunch();
            else StartGame(item);
        }

        Popup LauncherWindow()
        {
            var candidates = LaunchChoices();
            var current = CurrentLauncher();
            string hint = candidates.Count == 0 ?
                "目前只找到了存档。请添加已解压的游戏目录，或扫描本地磁盘。" :
                "请核对路径，只启动可信的程序。游戏库会记住启动版本，保留当前的目录配对。";
            var p = Dialog(candidates.Count == 0 ? "定位游戏" : "选择游戏版本",780,530,hint);
            foreach (var item in candidates)
            {
                var row = new DockPanel();
                bool selected = Library.IgnoreCase.Equals(current?.Exe,item.Exe);
                var buttons = Row();
                var reveal = Button(Icon("\uE8B7"),() => Reveal(item.Root),"Plain");
                reveal.ToolTip = "打开游戏目录";
                buttons.Children.Add(Space(reveal,r:6));
                bool active = running.Contains(item.Root);
                var start = Button(active ? "运行中" : "启动",() => { p.Close(); StartGame(item); },selected ? "Primary" : null);
                start.MinWidth = 80;
                start.IsEnabled = !active;
                buttons.Children.Add(start);
                DockPanel.SetDock(buttons,Dock.Right);
                row.Children.Add(buttons);
                var details = new StackPanel();
                var heading = new DockPanel();
                if (selected)
                {
                    var tag = Box(Text("当前版本",12,Accent,true),Lilac,5,new Thickness(8,2,8,2));
                    DockPanel.SetDock(tag,Dock.Left);
                    heading.Children.Add(Space(tag,r:9));
                }
                var title = Text(item.Name,15,Ink,true);
                title.ToolTip = item.Name;
                heading.Children.Add(title);
                details.Children.Add(heading);
                var caption = Text((!Library.IgnoreCase.Equals(item.Shelf.Key,game.Key) ? "手动关联目录  ·  " : "") +
                    item.Shelf.Title + "  ·  " + item.Shelf.Caption,13,Muted);
                caption.ToolTip = caption.Text;
                details.Children.Add(Space(caption,t:5));
                row.Children.Add(Space(details,r:12));
                var card = new StackPanel();
                card.Children.Add(row);
                card.Children.Add(Space(Paragraph(item.Exe),t:8));
                p.List.Children.Add(Space(Surface(card,16),r:6,b:10));
            }
            if (candidates.Count == 0)
            {
                var instructions = new StackPanel();
                instructions.Children.Add(Text("如何找到游戏目录",15,Ink,true));
                instructions.Children.Add(Space(Paragraph("选择同时包含 game、renpy、lib 和启动程序的文件夹。也可以关闭此窗口，将游戏 EXE 拖入主窗口。"),t:6));
                p.List.Children.Add(Surface(instructions,16));
            }
            var close = Button("关闭",p.Close,"Plain");
            close.HorizontalAlignment = HorizontalAlignment.Left;
            p.Bottom.Children.Add(close);
            p.Actions.Children.Add(Button("扫描本地磁盘",async () => { p.Close(); await Scan(true); }));
            p.Actions.Children.Add(Space(Button("添加游戏目录",async () => {
                p.Close();
                await Browse(b == null && a?.Where.IsAppData == true ? (bool?)false : null);
            }),10));
            return p;
        }

        void ChooseLaunch() { if (game != null) LauncherWindow().Show(); }

        async void StartGame(GameLaunch item)
        {
            if (writing || scanning != null || !running.Add(item.Root)) return;
            try
            {
                using var process = item.Start();
                prefs.Launchers[game.PreferenceKey] = item.Exe;
                gameIcons.Remove(game);
                DrawGames();
                prefs.Selected = game.PreferenceKey;
                Remember();
                ShowLauncher();
                Toast("已启动 " + item.Name);
                await Task.Run(() => process.WaitForExit());
                if (!Window.IsVisible) return;
                while (Window.IsVisible && (writing || scanning != null || slotDrag != null || Window.OwnedWindows.Cast<Window>().Any(w => w.IsVisible)))
                    await Task.Delay(450);
                if (Window.IsVisible) await Scan();
            }
            catch (Exception e) { if (Window.IsVisible) Error(e); }
            finally
            {
                running.Remove(item.Root);
                if (Window.IsVisible) ShowLauncher();
            }
        }
    }
}
