using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Diagnostics;
using System.Web.Script.Serialization;

namespace SaveManager
{
    internal sealed class RoutePrompt
    {
        public string kind {get;set;}
        public string question {get;set;}
        public string[] options {get;set;}
        public string[] reasons {get;set;}
        public int pick {get;set;}
        public bool? suggested {get;set;}
        public int number {get;set;}
        public object[] at {get;set;}
        public string[][] aliases {get;set;}
        public string[] questions {get;set;}
        public string surface {get;set;}
        public bool partial {get;set;}
        public int limit {get;set;}
        public string allow {get;set;}
        public string exclude {get;set;}
        public string[] bindings {get;set;}
        public int dials {get;set;}
        internal string GuideHint;
        internal bool GuideSkip,Guided;
    }
    internal sealed class RouteEnd
    {
        public string name {get;set;}
        public int count {get;set;}
        public int auto {get;set;}
        public string version {get;set;}
        public string saveId {get;set;}
        public string stop {get;set;}
        public string chapter {get;set;}
        public string[] earned {get;set;}
        public int earnedCount {get;set;}
        public bool local {get;set;}
        public bool custom {get;set;}
        public object[] at {get;set;}
        public string reason {get;set;}
    }
    internal sealed class GallerySelection
    {
        public string[] fields {get;set;}
        public bool relock {get;set;}
    }
    internal sealed class GalleryEntry
    {
        public string kind {get;set;}
        public string name {get;set;}
        public string[] fields {get;set;}
    }
    internal sealed class GalleryReport
    {
        public GalleryEntry[] entries {get;set;}
        public string version {get;set;}
        public string[] enabled {get;set;}
        internal bool relock;
        internal int changed;
        public string[] fields {get;set;}
        public string saveId {get;set;}
        public bool local {get;set;}
        public bool custom {get;set;}
        public int count {get;set;}
        public bool verified {get;set;}
        public string reason {get;set;}
    }
    internal sealed class RouteHost
    {
        internal string Bootstrap,Python;
        internal bool Native;
        internal RouteHost(GameLaunch install)
        {
            if (install?.Shelf?.Where==null || install.Root==null || !Discovery.FindLaunchers(install.Root).Contains(install.Exe,Library.IgnoreCase))
                throw new IOException("请先选择可信的 Windows 游戏安装目录。");
            RouteEngine.NoLinks(install.Root);
            var stem=Path.GetFileNameWithoutExtension(install.Exe);
            Bootstrap=new[]{stem+".py",Regex.Replace(stem,"-(32|64)$","")+".py"}
                .FirstOrDefault(p=>!p.StartsWith("-") && File.Exists(Path.Combine(install.Root,p)));
            var dirs=new[]{@"lib\py3-windows-x86_64",@"lib\windows-x86_64",@"lib\py3-windows-i686",@"lib\windows-i686"};
            foreach (var dir in dirs)
            {
                var driver=Path.Combine(dir,"pythonw.exe");
                if (File.Exists(Path.Combine(install.Root,driver))) { Python=driver;break; }
                var local=Path.Combine(dir,install.Name);
                if (File.Exists(Path.Combine(install.Root,local))) { Python=local; Native=true;break; }
            }
            if (Bootstrap==null || Python==null || !Directory.Exists(Path.Combine(install.Root,"renpy")))
                throw new IOException("缺少游戏自带的 Windows 运行库或同名 .py 引导文件。请选用完整的 Ren’Py 7 或 8 发行目录。");
        }
    }

    internal static partial class RouteEngine
    {
        static readonly UTF8Encoding Utf = new UTF8Encoding(false,true);
        static T Read<T>(string file)
        {
            NoLinks(file);
            if (!File.Exists(file) || new FileInfo(file).Length>2097152) throw new InvalidDataException("没有收到完整的游戏分析结果。");
            return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(file,Utf));
        }
        static void Write(string file,object obj)
        {
            File.WriteAllText(file,new JavaScriptSerializer().Serialize(obj),Utf);
        }
        static string Script(RouteWorkspace work,string name,string content)
        {
            string file=Path.Combine(work.Game,"game","zz_route_"+name+".rpy");
            if (File.Exists(file) || File.Exists(file+"c")) throw new InvalidDataException("副本中有重名辅助文件，请检查安装目录。");
            File.WriteAllText(file,content,Utf);
            return file;
        }
        static void Uninstall(string script)
        {
            File.Delete(script);
            File.Delete(script+"c");
        }
        static string Savedir(RouteWorkspace work) => Directory.CreateDirectory(Path.Combine(work.Root,"ProfileSaves")).FullName;

        static void Execute(RouteWorkspace work,RouteHost host,Action<string> progress,CancellationToken token,
            string load=null,Func<RoutePrompt,string> ask=null,bool gallery=false,string profile=null,Action<ManualSession> manual=null, GuideSession guide=null,
            Func<string[],int> pickChapter=null)
        {
            string folder=work.Game;
            var info=ProcessInfo(work.Root,folder,load,load!=null);
            info.FileName=Path.Combine(folder,host.Python);
            info.EnvironmentVariables.Remove("RENPY_RENDERER");
            if (ask!=null) info.EnvironmentVariables.Remove("RENPY_SKIP_SPLASHSCREEN");
            info.Arguments=(host.Native ? "" : "\""+host.Bootstrap+"\" ")+"--savedir \""+Savedir(work)+"\"";
            if (profile!=null) info.EnvironmentVariables["RENPY_PATH_TO_SAVES"]=profile;
            info.EnvironmentVariables["RENPY_SIMPLE_EXCEPTIONS"]="1";
            var elapsed=Stopwatch.StartNew();
            int n=1;
            token.ThrowIfCancellationRequested();
            using var child=Process.Start(info) ?? throw new IOException("无法启动游戏副本。");
            using var job=RouteJob.Track(child);
            Action<ManualSession> show=manual;
            if(guide!=null && manual!=null) show=session=>{
                if(session!=null && guide.Opened() is string note)
                    session.Reason="攻略提示　"+note+"\n"+session.Reason;
                manual(session);
            };
            using var control=new RouteControl(child,folder,show,elapsed,progress);
            try
            {
                while (!child.WaitForExit(guide==null ? 110 : 42))
                {
                    token.ThrowIfCancellationRequested();
                    if(ask!=null)
                    {
                        control.Poll();
                        if(control.Active) continue;
                    }
                    // Story generation can span many chapters. Keep the original
                    // deadline for independent gallery checks and native loading.
                    if (elapsed.Elapsed.TotalSeconds>(ask==null ? 150 : 600)) throw new IOException("游戏等待时间过长。该游戏可能使用了特殊交互或小游戏，已停止副本。");
                    string request=Path.Combine(folder,"request"+n+".json");
                    if (ask==null || !File.Exists(request)) continue;
                    var q=Read<RoutePrompt>(request);
                    bool selectChapter=q?.kind=="chapter" && pickChapter!=null;
                    bool special=guide!=null && (q?.kind=="play" || q?.kind=="puzzle" || q?.kind=="cue");
                    if (q?.options==null || (q.options.Length<1 && q.kind!="play") || q.options.Length>250 || q.number<0 ||
                        (!selectChapter && !special && q.kind!="menu" && q.kind!="screen" && q.kind!="text") ||
                        q.reasons==null || q.pick<0 || q.pick>=Math.Max(q.options.Length,1) || (!special && q.kind!="text" && q.options.Length!=q.reasons.Length))
                        throw new InvalidDataException("无效的选项数据。");
                    elapsed.Stop();
                    string answer;
                    if (selectChapter)
                    {
                        if (q.options.Any(s => s==null || !Regex.IsMatch(s,@"\A第 [1-9][0-9]{0,2} 章\z")) ||
                            q.options.Distinct().Count()!=q.options.Length)
                            throw new InvalidDataException("章节列表无效。");
                        int selected=pickChapter(q.options);
                        if (selected<0) throw new OperationCanceledException();
                        if (selected>=q.options.Length) throw new InvalidDataException("所选章节无效。");
                        answer=selected.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        pickChapter=null;
                        progress("正在前往"+q.options[selected]+"末…");
                    }
                    else answer=guide==null ? ask(q) : guide.Resolve(q,ask,progress,token);
                    if (answer==null) throw new OperationCanceledException();
                    token.ThrowIfCancellationRequested();
                    elapsed.Start();
                    string path=Path.Combine(folder,"answer"+(n++)+".json");
                    bool takeover=answer==ManualSession.ManualAnswer;
                    var hint=q.GuideHint??"";
                    Write(path+".new",new{answer=takeover ? "" : answer,takeover,guided=q.Guided,
                        hint=hint.Length<=230 ? hint : hint.Substring(0,230)+"…"});
                    File.Move(path+".new",path);
                    if (!selectChapter && !takeover && !q.Guided && q.kind!="cue") progress($"已处理 {q.number} 次选择，继续分析…");
                }

                token.ThrowIfCancellationRequested();
                if (File.Exists(Path.Combine(folder,"failed.json")))
                {
                    var problem=Read<RouteEnd>(Path.Combine(folder,"failed.json"));
                    if (pickChapter!=null && problem.reason?.Contains("章节")==true) throw new IOException(problem.reason);
                    throw new IOException(problem.reason+"  "+string.Join(" · ",problem.at));
                }
                if (control.Active && !File.Exists(Path.Combine(folder,"end.json")))
                    throw new IOException("手动操作期间游戏副本已退出，本次没有生成存档。");
                if (child.ExitCode!=0)
                {
                    if (Environment.GetEnvironmentVariable("ROUTE_TEST_TRACE")=="1")
                    {
                        Console.WriteLine("Engine status "+child.ExitCode);
                        foreach (var file in new[]{"log.txt","traceback.txt","failure.txt","errors.txt","end.json","resume.txt"})
                            if (File.Exists(Path.Combine(folder,file)))
                                Console.WriteLine(string.Join("\n",File.ReadLines(Path.Combine(folder,file)).Reverse().Take(17).Reverse()));
                    }
                    if (gallery && File.Exists(Path.Combine(folder,"gallery.json")))
                        throw new IOException(Read<GalleryReport>(Path.Combine(folder,"gallery.json")).reason);
                    throw new IOException(load==null ? "游戏副本未能运行完毕，请检查游戏版本与脚本。" : "原生读档未回到预期剧情位置，未收藏。");
                }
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

        static Snapshot AutoGenerate(GameLaunch install,RouteChoices choices,SnapshotStore archive,string slot,
            Action<string> progress,CancellationToken cancel)
        {
            var host = new RouteHost(install);
            var guide=choices.Guide==null ? null : choices.GuideCursor??new GuideSession(choices.Guide);
            if(guide!=null && (guide.Plan!=choices.Guide || guide.Plan.Steps.Length==0 || guide.Plan.Steps.Length>5000))
                throw new InvalidDataException("攻略没有可用的步骤，请重新导入。");
            if (!Regex.IsMatch(slot??"",@"\A[1-9][0-9]{0,3}-[1-9][0-9]{0,2}\z") || choices.Ask==null)
                throw new ArgumentException("请选择有效档位和交互方式。");
            using var work=new RouteWorkspace(install.Root,progress);
            Prepare(install.Root,work.Game,progress,cancel,host);
            string title="路线存档 · "+slot;
            string target=null;
            bool chapters=choices.PickChapter!=null;
            int Pick(string[] labels)
            {
                int index=choices.PickChapter(labels);
                if (index>=0 && index<labels.Length) target=labels[index];
                return index;
            }
            Write(Path.Combine(work.Game,"plan.json"),new {mode="observe",slot,title,each=choices.Each || guide!=null,guide=guide!=null,chapters});
            string tracker=Script(work,"gallery",Layout.RouteGallery);
            string chapterScript=chapters ? Script(work,"chapters",Layout.RouteChapters) : null;
            var planner=Script(work,"planner",Layout.RoutePlanner);
            var auto=Script(work,"auto",Layout.AutoRoute);
            string player=guide==null ? null : Script(work,"guide",Layout.GuidePlay);
            progress(chapters ? "正在读取游戏脚本，识别可选章节…" : "正在分析游戏选项并自动游玩…");
            Execute(work,host,progress,cancel,ask:choices.Ask,manual:choices.Manual,guide:guide,
                pickChapter:chapters ? Pick : null);
            var end=Read<RouteEnd>(Path.Combine(work.Game,"end.json"));
            if (end.at?.Length!=2 || string.IsNullOrEmpty(end.stop)) throw new IOException("未找到本路线的结束位置。");
            if (chapters)
            {
                if (target==null || end.stop!="chapter" || end.chapter!=target)
                    throw new IOException("未到达指定章节，未收藏存档。");
                title=target+"末 · "+title;
                Uninstall(chapterScript);
            }
            Uninstall(tracker);
            Uninstall(auto);
            if(player!=null) Uninstall(player);
            Uninstall(planner);
            string dir=Savedir(work);
            var file=Directory.EnumerateFiles(dir,slot+"*.save")
                .SingleOrDefault(x=>new Slot { Name=Path.GetFileName(x) }.Id==slot);
            if (file==null) throw new IOException("游戏没有生成标准手动存档。");
            NoLinks(file);
            var entry=SaveReader.Read(file);
            if (entry.Error.Length!=0 || !entry.HasPreview || entry.SaveName!=title)
                throw new InvalidDataException("存档或预览图未通过检查。"+entry.Error);
            progress("已到达"+(target==null ? "所选路线末尾" : target+"末")+"，正在重启副本读档…");
            var verify=Script(work,"verify",Layout.AutoVerify);
            Execute(work,host,progress,cancel,load:slot);
            Uninstall(verify);
            if (!File.Exists(Path.Combine(work.Game,"verified.txt")) || SaveReader.Read(file).Hash!=entry.Hash)
                throw new IOException("读档位置变化，未保存结果。");

            string id=string.IsNullOrEmpty(end.saveId) ? install.Shelf.Key : end.saveId;
            string version=entry.GameVersion.Length>0 ? entry.GameVersion : install.Shelf.Where.Version;
            var shelf = new Shelf { Key=id, LocalOnly=end.local, CustomPath=end.custom, Where=new Location {
                Path=dir, GameRoot=install.Root, GameTitle=install.Shelf.Title, SaveId=id, Version=version
            } };
            shelf.Files.Add(Path.GetFileName(file),entry);
            string label=guide==null ? $"路线末尾 · {end.name} · {end.auto}/{end.count} 次自动选择 · {slot}" :
                $"攻略路线 · {end.name} · 进度 {guide.Position}/{guide.Plan.Steps.Length} · {slot}";
            if (target!=null) label=target+"末 · "+(guide==null ? $"自动选择 {end.auto}/{end.count} 次" :
                $"攻略进度 {guide.Position}/{guide.Plan.Steps.Length}")+" · "+slot;
            cancel.ThrowIfCancellationRequested();
            string[] earned=end.earned;
            if (earned==null || earned.Length>20000 || end.earnedCount<0 || end.earnedCount>earned.Length ||
                earned.Any(f=>string.IsNullOrEmpty(f) || f.Length>1024 || f.Any(char.IsControl)) ||
                earned.Distinct(StringComparer.Ordinal).Count()!=earned.Length || earned.Sum(f=>f.Length)>240000)
                earned=null;
            if (earned!=null && end.earnedCount>0) label+=" · 触发 "+end.earnedCount+" 项画廊";
            return archive.Create(shelf.Title,label.Length>80 ? label.Substring(0,80) : label,shelf,null,entry,
                generated:true,galleryFields:earned);
        }

        // The native process constructs the list from script conditions on each launch.
        // The manager only sends keys from this list, never expressions to execute.
        static GalleryReport AnalyzeGallery(RouteWorkspace work,RouteHost host,Action<string> progress,
            CancellationToken cancel,string profile=null,bool existing=false,GalleryReport previous=null,GallerySelection selection=null)
        {
            bool scan=selection==null;
            var selected=new System.Collections.Generic.HashSet<string>(selection?.fields ?? Array.Empty<string>(),StringComparer.Ordinal);
            if (!scan && (previous==null || selected.Count==0 || !selected.IsSubsetOf(previous.fields) ||
                previous.entries.Any(e=>e.fields.Any(selected.Contains) && !e.fields.All(selected.Contains))))
                throw new InvalidDataException("所选画廊项目已变化，请重新分析。");
            var original=new System.Collections.Generic.HashSet<string>(previous?.enabled ?? Array.Empty<string>(),StringComparer.Ordinal);
            var expected=new System.Collections.Generic.HashSet<string>(original,StringComparer.Ordinal);
            if (selection?.relock==true) expected.ExceptWith(selected);
            else expected.UnionWith(selected);
            string script=Script(work,"gallery",Layout.RouteGallery);
            string record=Path.Combine(work.Game,"gallery.json");
            try
            {
                GalleryReport item=null;
                foreach (string mode in scan ? new[]{"scan"} : new[]{"gallery","gallery_check"})
                {
                    progress(mode=="scan" ? "正在识别画廊条件…" : mode=="gallery" ? "正在副本中测试选定项目…" : "正在重启副本，核对所选项目和其他画廊记录…");
                    File.Delete(record);
                    Write(Path.Combine(work.Game,"plan.json"),new {mode,existing,selection});
                    Execute(work,host,progress,cancel,gallery:true,profile:profile);
                    item=Read<GalleryReport>(record);
                    if (item==null || !item.verified || item.count==0)
                    {
                        if (scan && item!=null && !item.verified) return item;
                        throw new IOException(item?.reason ?? "未能核对画廊进度。");
                    }
                    if (item.fields?.Length!=item.count || item.enabled==null || item.entries==null ||
                        item.entries.Any(e=>e?.fields==null || e.fields.Length==0 || string.IsNullOrEmpty(e.kind) || string.IsNullOrEmpty(e.name)) ||
                        !item.entries.SelectMany(e=>e.fields).OrderBy(f=>f,StringComparer.Ordinal).SequenceEqual(item.fields.OrderBy(f=>f,StringComparer.Ordinal)) ||
                        item.fields.Distinct().Count()!=item.count || item.enabled.Except(item.fields).Any())
                        throw new IOException("游戏返回的画廊列表不完整。");
                    if (previous!=null && (item.version!=previous.version || item.saveId!=previous.saveId || item.local!=previous.local || item.custom ||
                        !item.fields.SequenceEqual(previous.fields) || (!scan && (!expected.SetEquals(item.enabled) ||
                        previous.entries.Length!=item.entries.Length || previous.entries.Where((e,i)=>
                            e.kind!=item.entries[i].kind || e.name!=item.entries[i].name || !e.fields.SequenceEqual(item.entries[i].fields)).Any()))))
                        throw new IOException("画廊条件或未选项目在读回时发生变化，未写入。");
                }
                if (!scan)
                {
                    item.relock=selection.relock;
                    item.changed=previous.entries.Count(e=>e.fields.Any(f=>selected.Contains(f) &&
                        (original.Contains(f)==selection.relock)));
                }
                return item;
            }
            finally { Uninstall(script); }
        }
    }
}

