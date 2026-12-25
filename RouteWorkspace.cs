using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace SaveManager
{
    // Keep the lease until all engine processes have exited.
    internal sealed class RouteWorkspace : IDisposable
    {
        internal static readonly string Parent = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data","Temp"));
        const string Marker = ".route-library-v19";
        readonly Action<string> report;
        readonly FileStream lease;
        internal readonly string Root, Game;

        internal RouteWorkspace(string install,Action<string> progress)
        {
            report = progress;
            Root = Path.Combine(Parent,Guid.NewGuid().ToString("N"));
            Game = Path.Combine(Root,"Game");
            if (Root.StartsWith(install.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
                throw new IOException("请将管理器放在游戏目录以外，再生成路线。");
            RouteEngine.NoLinks(Root);
            if (Directory.Exists(Root)) throw new IOException("临时目录已被占用。");
            Directory.CreateDirectory(Root);
            lease = File.Open(Path.Combine(Root,Marker),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
            using var writer = new StreamWriter(lease,System.Text.Encoding.ASCII,128,true);
            writer.Write(Path.GetFileName(Root));
        }

        internal static void Recover()
        {
            try
            {
                if (!Directory.Exists(Parent)) return;
                RouteEngine.NoLinks(Parent);
                foreach (string root in Directory.GetDirectories(Parent))
                    if (File.Exists(Path.Combine(root,Marker))) Clean(root,null);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        static void Clean(string root,Action<string> progress)
        {
            if (Path.GetDirectoryName(Path.GetFullPath(root)) != Parent || !Guid.TryParseExact(Path.GetFileName(root),"N",out _)) return;
            string marker=Path.Combine(root,Marker);
            for (int n=0;n<3;n++)
            {
                try
                {
                    RouteEngine.NoLinks(marker);
                    using (var stream = File.Open(marker,FileMode.Open,FileAccess.ReadWrite,FileShare.Delete))
                    {
                        if (stream.Length != 32 || new StreamReader(stream).ReadToEnd()!=Path.GetFileName(root)) return;
                        foreach (var process in Process.GetProcessesByName("pythonw"))
                        {
                            using (process)
                            {
                                try { if (process.MainModule.FileName.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase)) return; }
                                catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
                            }
                        }
                        // Leave the marker until the copy is gone so a partial cleanup can be retried.
                        foreach (var dir in Directory.EnumerateDirectories(root))
                        {
                            RouteEngine.NoLinks(dir);
                            Directory.Delete(dir,true);
                        }
                        foreach (var file in Directory.EnumerateFiles(root))
                            if (file!=marker) File.Delete(file);
                        File.Delete(marker);
                    }
                    Directory.Delete(root);
                    return;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    if (progress==null) return;
                    if (n==2) progress("有临时文件被占用。下次启动将重试清理。");
                    else Thread.Sleep(150);
                }
            }
        }
        public void Dispose()
        {
            lease.Dispose();
            Clean(Root,report);
        }
    }
}
