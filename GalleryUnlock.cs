using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace SaveManager
{
    internal static partial class RouteEngine
    {
        // Identify the game using a blank profile. Only ever edit a private, authenticated copy.
        internal static GalleryReport ChangeGallery(GameLaunch install,string app,SyncEngine sync,string[] roots,
            Func<GalleryReport,string[],GallerySelection> choose,Action<string> progress,CancellationToken cancel)
        {
            var host=new RouteHost(install);
            using var work=new RouteWorkspace(install.Root,progress);
            Prepare(install.Root,work.Game,progress,cancel,host);
            var report=AnalyzeGallery(work,host,progress,cancel,null,false);
            if (!report.verified || report.count==0) return report;
            if (report.custom) throw new IOException("游戏指定了特殊存档目录，未改动画廊。");
            var related=roots.Concat(new[]{install.Root}).Distinct(Library.IgnoreCase).ToArray();
            GameActivity.Check(related);
            Location[] Locations() => RouteInstall.Resolve(install,app,report.saveId,report.local).ToArray();
            string[] Files(Location[] dirs) => dirs.SelectMany(where =>
                Directory.Exists(Path.Combine(where.Path,"sync")) ? new[]{where.Path,Path.Combine(where.Path,"sync")} : new[]{where.Path})
                .Select(dir=>Path.Combine(dir,"persistent")).ToArray();
            var locations=Locations();
            string[] paths=Files(locations);
            var before=paths.Select(SyncEngine.Digest).ToArray();
            if (before.Where(h=>h!=null).Distinct().Count()>1)
                throw new IOException("多个目录的 persistent 记录不同。为避免丢失偏好和解锁记录，本次未写入。请先正常启动并退出游戏，让引擎合并记录。");

            cancel.ThrowIfCancellationRequested();
            GameActivity.Check(related);
            // Discard every profile used during discovery, even the native sync mirror.
            string local=Path.Combine(work.Game,"game","saves");
            if (Directory.Exists(local))
            {
                NoLinks(local);
                Directory.Move(local,Path.Combine(work.Root,"ScanLocal"));
            }
            Directory.Move(Savedir(work),Path.Combine(work.Root,"ScanSystem"));
            string source=Path.Combine(Savedir(work),"persistent");
            int existing=Array.FindIndex(before,h=>h!=null);
            if (existing>=0)
            {
                NoLinks(paths[existing]);
                File.Copy(paths[existing],source);
                File.SetAttributes(source,FileAttributes.Normal);
                if (SyncEngine.Digest(source)!=before[existing]) throw new IOException("画廊数据发生变化，请重新分析。");
                Directory.CreateDirectory(local);
                File.Copy(source,Path.Combine(local,"persistent"));
            }
            // --savedir remains private. Let the game's own engine authenticate and sign
            // the copy with its ordinary local profile, without exporting the signing keys.
            string profile=locations.Length>1 ? Path.GetDirectoryName(locations[1].Path) : app;
            NoLinks(Path.Combine(profile,"tokens","security_keys.txt"));
            if (host.Python.Contains("py3-") && !string.IsNullOrEmpty(report.saveId) &&
                !File.Exists(Path.Combine(profile,"tokens","security_keys.txt")))
                throw new IOException("请先在本机正常运行一次游戏并退出，建立原生存档环境。");
            if (existing>=0)
            {
                progress("正在读取现有画廊进度…");
                report=AnalyzeGallery(work,host,progress,cancel,profile,true,report);
                if (!report.verified) return report;
            }
            var selection=choose(report,paths) ?? throw new OperationCanceledException();
            cancel.ThrowIfCancellationRequested();
            var opened=new HashSet<string>(report.enabled,StringComparer.Ordinal);
            if (!selection.fields.Any(f=>opened.Contains(f)==selection.relock) || (existing<0 && selection.relock))
            {
                report.relock=selection.relock;
                return report;
            }
            var check=AnalyzeGallery(work,host,progress,cancel,profile,existing>=0,report,selection);
            if (!check.verified || check.saveId!=report.saveId || check.local!=report.local || check.custom ||
                !report.fields.SequenceEqual(check.fields)) throw new IOException("重新验证时画廊条件发生变化，未写入。");
            string hash=SyncEngine.Digest(source);
            if (hash==null || !paths.SequenceEqual(Files(Locations()),Library.IgnoreCase))
                throw new IOException("画廊目录已变化，请重新分析。");
            cancel.ThrowIfCancellationRequested();
            GameActivity.Check(related);
            progress("正在备份并写入画廊记录…");
            var copies = paths.Select((path,i)=>new CopyItem { From=source,To=path,SourceHash=hash,TargetHash=before[i] }).ToList();
            sync.ApplyGallery(copies,(selection.relock ? "回锁画廊 · " : "解锁画廊 · ")+install.Shelf.Title);
            return check;
        }
    }

    partial class Manager
    {
        void OpenGalleryUnlock()
        {
            if (game==null || writing || scanning!=null) return;
            try
            {
                var install=RouteLauncher("管理画廊");
                if (install!=null) GalleryUnlockWindow(install).Show();
            }
            catch (Exception ex) { Error(ex); }
        }

        Popup GalleryUnlockWindow(GameLaunch install)
        {
            var p=Dialog("管理画廊",690,496,install.Shelf.Title+"   ·   "+install.Shelf.Version);
            var body=new StackPanel();
            body.Children.Add(Text("图片、剧情回放与音乐室",17,Ink,true));
            body.Children.Add(Space(Paragraph("先分析游戏，再按类别或单个项目选择解锁、回锁。确认前可以查看当前状态和写入位置。",Ink),t:9));
            body.Children.Add(Space(Paragraph("只更新画廊记录（persistent），不会改动剧情存档。每次写入前都会备份，可在「备份记录」中撤销。"),t:9));
            body.Children.Add(Space(Paragraph("请先退出游戏。仅运行可信来源的本地游戏。自定义画廊可能只能识别部分条件。",Warning),t:9));
            body.Children.Add(Space(Paragraph(install.Exe,Muted,12),t:12));
            p.List.Children.Add(Surface(body,16));
            var status=Paragraph("尚未更改任何记录。");
            status.MaxHeight=66;
            p.Bottom.Children.Add(Space(status,r:8));
            var close=new Button{ Content="取消" };
            var begin=new Button{ Content="分析画廊", Style=(Style)Window.Resources["Primary"] };
            p.Actions.Children.Add(close);
            p.Actions.Children.Add(Space(begin,l:8));
            CancellationTokenSource active=null;
            void Stop()
            {
                if (active!=null) { active.Cancel(); close.IsEnabled=false; }
                else p.Close();
            }
            close.Click+=(_,__)=>Stop();
            p.Win.Closing+=(_,e)=>{ if (active!=null) { e.Cancel=true;Stop(); } };
            begin.Click+=async (_,__)=>{
                if (writing || active!=null) return;
                using var source=new CancellationTokenSource();
                active=source; writing=true; begin.IsEnabled=false; close.Content="停止";
                status.Text="正在准备副本…";
                var roots=AllShelves.Where(s=>Library.IgnoreCase.Equals(s.Key,install.Shelf.Key))
                    .Select(s=>s.Where.GameRoot).Where(r=>r!=null).ToArray();
                IProgress<string> progress = new Progress<string>(s=>{if (active==source) status.Text=s;});
                GallerySelection ConfirmWrite(GalleryReport g,string[] paths)
                {
                    // The optional archive lookup runs in the worker, not the UI thread.
                    GalleryRoute[] routes=null;
                    try { routes=GalleryRoute.Match(install,g,snapshots.List()); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                    return p.Win.Dispatcher.Invoke<GallerySelection>(()=>{
                        if (source.IsCancellationRequested) return null;
                        GallerySelection selection=null;
                        var review=GalleryPicker(g,paths,value=>selection=value,routes);
                        review.Win.Owner=p.Win;
                        review.Show();
                        return selection;
                    });
                }
                try
                {
                    var result=await Task.Run(()=>RouteEngine.ChangeGallery(install,appRoot,sync,roots,ConfirmWrite,progress.Report,source.Token));
                    if (!result.verified) { status.Text=result.reason;status.ToolTip=status.Text; }
                    else if (result.changed==0) status.Text="所选项目已处于目标状态，无需写入。";
                    else
                    {
                        body.Children.Clear();
                        body.Children.Add(Text($"已{(result.relock ? "回锁" : "解锁")}并验证 {result.changed} 项",17,Success,true));
                        body.Children.Add(Space(Paragraph("重新启动游戏即可查看画廊与回放。原记录已备份，可在「备份记录」中撤销。",Ink),t:10));
                        if (!string.IsNullOrEmpty(result.reason)) body.Children.Add(Space(Paragraph(result.reason,Warning),t:10));
                        status.Text="画廊记录已写入。";
                        begin.Visibility=Visibility.Collapsed;
                    }
                }
                catch (OperationCanceledException) { status.Text="已取消。"; }
                catch (Exception ex) { status.Text=ex.Message;status.ToolTip=ex.Message; }
                finally
                {
                    writing=false;active=null;close.Content="关闭";close.IsEnabled=begin.IsEnabled=true;
                }
            };
            return p;
        }
    }
}
