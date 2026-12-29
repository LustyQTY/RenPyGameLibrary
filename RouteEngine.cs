using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace SaveManager
{
    internal static partial class RouteEngine
    {
        internal static string Check(GameLaunch install)
        {
            if (install?.Shelf?.Where == null || string.IsNullOrEmpty(install.Root) ||
                install.Shelf.Where.SaveId != StrayProfile.Id || install.Shelf.Where.Version != StrayProfile.Version)
                return "当前游戏版本没有经过验证的路线，无法确定哪些选项能走到本次更新的结尾。";
            if (!Discovery.FindLaunchers(install.Root).Contains(install.Exe,Library.IgnoreCase))
                return "找不到选定的启动程序，请刷新游戏库后重试。";
            NoLinks(install.Root);
            return StrayProfile.CheckFiles(install.Root);
        }

        internal static string FreeSlot(IEnumerable<Shelf> shelves, IEnumerable<Snapshot> archive = null,string id = StrayProfile.Id,int size=6)
        {
            var used = new HashSet<string>();
            foreach (var shelf in shelves)
            {
                if (shelf.Problem != null) throw new IOException("有存档目录未完整读取，请先刷新再试。");
                foreach (var name in shelf.Files.Keys) used.Add(new Slot { Name = name }.Id);
            }
            // Two branches generated before either is restored should use different cells.
            if (archive != null)
                foreach (var part in archive.Where(x => x.Problem == null).SelectMany(x => x.Parts)
                    .Where(p => p.Generated && Library.IgnoreCase.Equals(p.SaveId,id)))
                    foreach (var name in part.Files.Keys) used.Add(new Slot { Name = name }.Id);
            for (int page = 1; page <= 9999; page++)
                for (int n = 1; n <= size; n++)
                    if (!used.Contains(page+"-"+n)) return page+"-"+n;
            throw new IOException("找不到空闲的手动档位。");
        }

        internal static void NoLinks(string path)
        {
            for (string p = path; p != null; p = Path.GetDirectoryName(p))
            {
                try
                {
                    if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("路线生成不支持链接目录或链接文件。");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
        }

        // Copy only the engine, story and assets. Never copy existing saves, caches, tokens or audio.
        static void Prepare(string source,string dest,Action<string> progress,CancellationToken cancel,RouteHost host=null)
        {
            var files = new List<string>();
            foreach (var dir in new[] {"game","lib","renpy"}) NoLinks(Path.Combine(source,dir));
            long size = 0;
            void Include(string relative)
            {
                cancel.ThrowIfCancellationRequested();
                string path = Path.Combine(source,relative);
                var flags = File.GetAttributes(path);
                if ((flags & FileAttributes.ReparsePoint) != 0) throw new IOException("副本来源含有链接，已停止生成。");
                if ((flags & FileAttributes.Directory) != 0)
                {
                    string name = Path.GetFileName(relative);
                    if (new[] {"__pycache__","cache","saves","tokens","sync"}.Contains(name,Library.IgnoreCase)) return;
                    foreach (string child in Directory.EnumerateFileSystemEntries(path))
                        Include(Path.Combine(relative,Path.GetFileName(child)));
                    return;
                }
                if (Library.IgnoreCase.Equals(Path.GetFileName(relative),"nvdrs.dll") ||
                    Library.IgnoreCase.Equals(Path.GetExtension(relative),".save") || Library.IgnoreCase.Equals(Path.GetFileName(relative),"persistent")) return;
                if (host==null && (relative.StartsWith(@"game\images\",StringComparison.OrdinalIgnoreCase) ||
                    relative.StartsWith(@"game\gui\",StringComparison.OrdinalIgnoreCase)))
                    if (!new[] {".png",".webp",".jpg",".webm"}.Contains(Path.GetExtension(relative),Library.IgnoreCase)) return;
                files.Add(relative);
                size += new FileInfo(path).Length;
            }
            if (host!=null)
            {
                Include(host.Bootstrap);
                Include("renpy");
                Include(Path.GetDirectoryName(host.Python));
                foreach (var folder in Directory.GetDirectories(Path.Combine(source,"lib"),"python*"))
                    Include(Path.Combine("lib",Path.GetFileName(folder)));
                Include("game");
            }
            else
            {
                foreach (string relative in new[] { StrayProfile.Bootstrap, "renpy", @"lib\py3-windows-x86_64",
                    @"lib\python3.9", @"game\images", @"game\gui", @"game\script_version.txt", @"game\COMIC.ttf", @"game\DejaVuSans.ttf" })
                    Include(relative);
                if (Directory.Exists(Path.Combine(source,"game","tl"))) Include(@"game\tl");
                foreach (string name in new[] { "buttons","chapter_2","gallery","gui","options","save_name","screens","script","stats__lore" })
                {
                    Include(@"game\"+name+".rpy");
                    Include(@"game\"+name+".rpyc");
                }
            }
            var drive = new DriveInfo(Path.GetPathRoot(dest));
            if (drive.AvailableFreeSpace < size + 256L * 1024 * 1024)
                throw new IOException("独立副本空间不足，请在 " + drive.Name + $" 预留约 {Math.Ceiling(size/1073741824.0+0.25)} GB。");
            long copied = 0;
            int last = -1;
            foreach (string relative in files)
            {
                cancel.ThrowIfCancellationRequested();
                string from = Path.Combine(source,relative), to = Path.Combine(dest,relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(from,to);
                File.SetAttributes(to,FileAttributes.Normal);
                copied += new FileInfo(to).Length;
                int percent = (int)(copied*100 / Math.Max(size,1));
                if (percent != last) progress($"正在准备独立副本   ·   {last = percent}%");
            }
            string issue = host==null ? StrayProfile.CheckFiles(dest) : null;
            if (issue != null) throw new IOException(issue);
        }

        static ProcessStartInfo ProcessInfo(string root,string game,string slot,bool verify)
        {
            var info = new ProcessStartInfo {
                FileName = Path.Combine(game,StrayProfile.Python), Arguments = StrayProfile.Bootstrap,
                WorkingDirectory = game, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            };
            var env = info.EnvironmentVariables;
            foreach (string key in env.Keys.Cast<string>().ToList())
                if (key.StartsWith("RENPY_",StringComparison.OrdinalIgnoreCase) || key.StartsWith("PYTHON",StringComparison.OrdinalIgnoreCase))
                    env.Remove(key);
            string Dir(string name) => Directory.CreateDirectory(Path.Combine(root,name)).FullName;
            env["TMP"] = env["TEMP"] = env["RENPY_SCREENSHOT_DIR"] = Dir("Temp");
            env["APPDATA"] = Dir("Roaming");
            env["LOCALAPPDATA"] = Dir("Local");
            env["HOME"] = env["USERPROFILE"] = Dir("Profile");
            env["RENPY_PATH_TO_SAVES"] = Dir(@"Roaming\RenPy");
            env["RENPY_SKIP_MAIN_MENU"] = env["RENPY_SKIP_SPLASHSCREEN"] = env["RENPY_DISABLE_SOUND"] = "1";
            env["RENPY_LANGUAGE"] = "None";
            env["RENPY_PERFORMANCE_TEST"] = "0";
            env["RENPY_RENDERER"] = "sw";
            env["PYTHONNOUSERSITE"] = "1";
            env["SDL_AUDIODRIVER"] = "dummy";
            env["SDL_VIDEODRIVER"] = "windows";
            env["SDL_VIDEO_WINDOW_POS"] = "-9000,-9000";
            if (verify) env["RENPY_AUTO_LOAD"] = slot;
            return info;
        }

        static void Run(string root,string game,string slot,bool verify,Action<string> progress,CancellationToken cancel,int chapter)
        {
            var info=ProcessInfo(root,game,slot,verify);

            cancel.ThrowIfCancellationRequested();
            progress(verify ? "正在重新启动副本，验证读档和剧情状态…" : chapter == 0 ?
                "正在从开场问答自动游玩…" : $"正在从开场自动游玩到第 {chapter} 章末…");
            var timer = Stopwatch.StartNew();
            using var child = Process.Start(info) ?? throw new IOException("无法启动独立副本。");
            using var job = RouteJob.Track(child);
            string log = Path.Combine(game,"events.jsonl");
            try
            {
                int count = 0;
                while (!child.WaitForExit(200))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (timer.Elapsed.TotalSeconds > 120) throw new IOException("运行超时，已停止副本。请核对游戏文件和版本。");
                    if (File.Exists(Path.Combine(game,"traceback.txt")) || File.Exists(Path.Combine(game,"errors.txt")))
                        throw new IOException("游戏副本运行出错，未能完成路线。请检查游戏文件是否完整。");
                    if (verify || !File.Exists(log)) continue;
                    try
                    {
                        using var stream = new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
                        using var reader = new StreamReader(stream);
                        int n = 0;
                        while (reader.ReadLine() is string line)
                            if (line.Contains("\"stage\": \"menu\"")) n++;
                        if (n > count) progress($"已完成 {count = n} / {(chapter == 1 ? 21 : 33)} 次菜单选择…");
                    }
                    catch (IOException) { }
                }
                cancel.ThrowIfCancellationRequested();
                string last = File.Exists(log) ? File.ReadLines(log).LastOrDefault() : null;
                if (child.ExitCode != 0 || last == null ||
                    !new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(last).TryGetValue("stage",out object stage) ||
                    (string)stage != (verify ? "verified" : "saved"))
                    throw new IOException(verify ? "无法验证独立读档、姓名或分支状态，未收藏。" :
                        chapter != 0 ? $"未能确认第 {chapter} 章的结束位置，未收藏。" : "实际菜单或结尾与路线不符，未收藏。");
            }
            finally
            {
                if (!child.HasExited)
                {
                    try { child.Kill(); } catch (InvalidOperationException) { }
                    child.WaitForExit(5000);
                }
            }
        }

        static SaveEntry Inspect(string game,string root,string slot,string title)
        {
            string file = slot+"-LT1.save";
            string first = Path.Combine(game,"game","saves",file);
            string second = Path.Combine(root,"Roaming","RenPy",StrayProfile.Id,file);
            NoLinks(first);
            NoLinks(second);
            var entry = SaveReader.Read(first);
            var mirror = SaveReader.Read(second);
            if (entry.Error.Length != 0 || mirror.Error.Length != 0 || entry.Hash != mirror.Hash ||
                entry.SaveName != title || entry.GameVersion != StrayProfile.Version || !entry.HasPreview)
                throw new InvalidDataException("游戏存档、预览图或两处副本的校验未通过。");
            return entry;
        }

        internal static Snapshot Generate(GameLaunch install, RouteChoices choices, SnapshotStore archive,
            string slot,Action<string> progress,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (choices.Generic) return AutoGenerate(install,choices,archive,slot,progress,cancel);
            string reason = Check(install);
            if (reason != null) throw new InvalidOperationException(reason);
            progress("正在分析分支条件和菜单…");
            string plan = StrayProfile.Plan(Path.Combine(install.Root,"game"),choices,slot,out var title,out var label);
            using var work = new RouteWorkspace(install.Root,progress);
            string root=work.Root,game=work.Game;
            Prepare(install.Root,game,progress,cancel);
            var utf8 = new UTF8Encoding(false,true);
            File.WriteAllText(Path.Combine(game,"plan.json"),plan,utf8);
            string play = Path.Combine(game,"game","zz_route_play.rpy");
            File.WriteAllText(play,Layout.RoutePlay,utf8);
            Run(root,game,slot,false,progress,cancel,choices.Chapter);
            var entry = Inspect(game,root,slot,title);

            // Remove both source and compiled automation before starting a fresh native load.
            File.Delete(play);
            File.Delete(play+"c");
            File.WriteAllText(Path.Combine(game,"game","zz_route_verify.rpy"),Layout.RouteVerify,utf8);
            Run(root,game,slot,true,progress,cancel,choices.Chapter);
            if (Inspect(game,root,slot,title).Hash != entry.Hash || Check(install) != null)
                throw new IOException("验证期间游戏或存档已变化，请刷新后重试。");
            Uninstall(Path.Combine(game,"game","zz_route_verify.rpy"));

            var shelf = new Shelf { Key=StrayProfile.Id, Where=new Location {
                Path=Path.GetDirectoryName(entry.Path), GameTitle=install.Shelf.Title,
                SaveId=StrayProfile.Id, Version=StrayProfile.Version
            } };
            shelf.Files.Add(Path.GetFileName(entry.Path),entry);
            progress("读档验证通过，正在保存至收藏…");
            cancel.ThrowIfCancellationRequested();
            return archive.Create(shelf.Title,label,shelf,null,entry,generated:true);
        }
    }
}
