using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SaveManager
{
    // User actions are queued. Only the worker that owns this particular
    // process and request number can handle them, even after cancellation.
    internal sealed class ManualSession
    {
        internal const string ManualAnswer = "\u001eLIBRARY_TAKE_OVER";
        internal string Reason {get;set;}
        internal IntPtr Window {get;set;}
        int requested, reveal;
        internal ManualSession(string reason) { Reason=reason; }
        internal void Resume() => Interlocked.Exchange(ref requested,1);
        internal void Show() => Interlocked.Exchange(ref reveal,1);
        internal bool Requested => Volatile.Read(ref requested)!=0;
        internal bool Reveal => Interlocked.Exchange(ref reveal,0)!=0;
    }

    // Restrict every operation to the SDL window of the private child. Never
    // use a game title, synthetic input, or a system-wide hotkey to find it.
    internal static class RouteGameWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left,Top,Right,Bottom; }
        delegate bool Visitor(IntPtr window,IntPtr unused);
        [DllImport("user32.dll")] static extern bool EnumThreadWindows(int thread,Visitor callback,IntPtr state);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder buf,int size);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Rect bounds);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int command);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr insertAfter,int x,int y,int width,int height,uint flags);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

        internal static bool Owned(IntPtr h, Process child) =>
            h!=IntPtr.Zero && !child.HasExited && GetWindowThreadProcessId(h,out int pid)!=0 && pid==child.Id;

        internal static IntPtr Find(Process child)
        {
            if (child.HasExited) return IntPtr.Zero;
            var result=IntPtr.Zero;
            var name=new StringBuilder(128);
            child.Refresh();
            foreach(ProcessThread thread in child.Threads)
            {
                using(thread)
                {
                    EnumThreadWindows(thread.Id,(h,_)=>{
                        if(GetClassName(h,name,name.Capacity)>0 && name.ToString().StartsWith("SDL",StringComparison.OrdinalIgnoreCase) &&
                           GetWindowRect(h,out var r) && r.Right-r.Left>100 && r.Bottom-r.Top>80 && Owned(h,child))
                        {
                            result=h;
                            return false;
                        }
                        return true;
                    },IntPtr.Zero);
                }
                if(result!=IntPtr.Zero) break;
            }
            return result;
        }

        internal static bool Visible(IntPtr h,Process child)
        {
            if(!Owned(h,child) || !IsWindowVisible(h) || IsIconic(h) || !GetWindowRect(h,out var r)) return false;
            var bounds=System.Drawing.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
            foreach(var screen in System.Windows.Forms.Screen.AllScreens)
                if(screen.WorkingArea.IntersectsWith(bounds)) return true;
            return false;
        }

        internal static void Present(IntPtr h, Process child)
        {
            if(!Owned(h,child) || !GetWindowRect(h,out var r)) return;
            var area=System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            int width=Math.Max(320,r.Right-r.Left),height=Math.Max(200,r.Bottom-r.Top);
            double scale=Math.Min(1.0,Math.Min(area.Width*.89/width,area.Height*.89/height));
            width=(int)(width*scale);
            height=(int)(height*scale);
            if(IsIconic(h)) ShowWindowAsync(h,9);
            // SWP_ASYNCWINDOWPOS avoids blocking the manager on the game loop.
            SetWindowPos(h,IntPtr.Zero,area.Left+(area.Width-width)/2,area.Top+(area.Height-height)/2,width,height,0x4040);
            ShowWindowAsync(h,5);
            SetForegroundWindow(h);
        }

        internal static void Park(IntPtr h,Process child)
        {
            if (Owned(h,child))
                SetWindowPos(h,IntPtr.Zero,-27000,-27000,0,0,0x4015);
        }
    }

    internal static partial class RouteEngine
    {
        internal sealed class Handoff
        {
            public string reason {get;set;}
            public object[] at {get;set;}
        }

        // The game acknowledges a resume only at a safe story boundary. While
        // a player is using the game, neither its timer nor the manager's
        // automated play deadline should decide the outcome of their input.
        sealed class RouteControl : IDisposable
        {
            readonly Process child;
            readonly string folder;
            readonly Action<ManualSession> notify;
            readonly Stopwatch elapsed;
            readonly Action<string> progress;
            readonly Stopwatch windowWait=new Stopwatch();
            ManualSession session;
            bool announced,sent;
            int number=1;

            internal RouteControl(Process process,string dir,Action<ManualSession> manual,Stopwatch timer,Action<string> report)
            { child=process; folder=dir; notify=manual; elapsed=timer; progress=report; }

            string PathFor(string kind) => Path.Combine(folder,kind+number+".json");
            internal bool Active => session!=null;
            internal void Poll()
            {
                if(session==null)
                {
                    if(!File.Exists(PathFor("manual"))) return;
                    var notice=Read<Handoff>(PathFor("manual"));
                    var reason=notice?.reason;
                    if (Environment.GetEnvironmentVariable("ROUTE_TEST_TRACE")=="1" && notice?.at!=null)
                        Console.WriteLine("Manual request at "+string.Join(" ",notice.at));
                    if(string.IsNullOrWhiteSpace(reason) || reason.Length>300) throw new InvalidDataException("缺少手动操作说明。");
                    if(notify==null) throw new IOException(reason);
                    session=new ManualSession(reason);
                    progress("准备切换至游戏副本…");
                    elapsed.Stop();
                    windowWait.Restart();
                }
                if(sent && File.Exists(PathFor("resumed")))
                {
                    RouteGameWindow.Park(session.Window,child);
                    number++;
                    Finish();
                    elapsed.Start();
                    progress("已交回自动游玩，正在继续分析…");
                    return;
                }
                if(!RouteGameWindow.Owned(session.Window,child))
                {
                    if(!windowWait.IsRunning) windowWait.Restart();
                    if(windowWait.Elapsed.TotalSeconds>18) throw new IOException("未找到可操作的游戏窗口，已停止本次生成。");
                    session.Window=RouteGameWindow.Find(child);
                    if(session.Window==IntPtr.Zero) return;
                    RouteGameWindow.Present(session.Window,child);
                    return;
                }
                if(windowWait.IsRunning)
                {
                    if(!RouteGameWindow.Visible(session.Window,child))
                    {
                        if(windowWait.Elapsed.TotalSeconds>18) throw new IOException("游戏窗口无法显示，已停止本次生成。");
                        RouteGameWindow.Present(session.Window,child);
                        return;
                    }
                    windowWait.Reset();
                }
                if(!announced)
                {
                    announced=true;
                    notify(session);
                }
                if(session.Reveal) RouteGameWindow.Present(session.Window,child);
                if(!sent && session.Requested)
                {
                    File.WriteAllText(PathFor("continue"),"{}",Utf);
                    sent=true;
                }
            }
            void Finish()
            {
                bool wasOpen=announced;
                announced=sent=false;
                session=null;
                if(wasOpen) notify(null);
            }
            public void Dispose() => Finish();
        }
    }
}
