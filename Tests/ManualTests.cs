using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Collections;

namespace SaveManager
{
    static class ManualTests
    {
        public static void Run(string root)
        {
            try { Test(root); }
            catch(Exception ex) { Console.WriteLine(ex);throw; }
        }
        static void Expect(bool ok,string text) { if(!ok) throw new IOException(text); }
        static void Test(string root)
        {
            string dir=Environment.GetEnvironmentVariable("ROUTE_GAME");
            Expect(File.Exists(Path.Combine(dir,"game","script.rpy")) &&
                File.ReadAllText(Path.Combine(dir,"game","script.rpy")).Contains("def harbor_manual_data"),"Prepare the -Manual fixture first.");
            var app=Directory.CreateDirectory(Path.Combine(root,"AppData")).FullName;
            using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(70));
            var shelves=Library.Read(Discovery.Find(app,new[]{dir},false,stop.Token,null),app,stop.Token,null).SelectMany(g=>g.Shelves);
            var launch=GameLaunch.Best(GameLaunch.Choices(shelves),null);
            Expect(launch.Shelf.Key=="HarborProbe-1797654919","Expected the isolated HarborProbe.");
            var archive=new SnapshotStore(Path.Combine(root,"Snapshots"));
            int opened=0,closed=0,asked=0;
            bool active=false;
            DateTime start=DateTime.UtcNow;
            var settings=new RouteChoices {
                Generic=true,
                Manual=s=>{
                    if (s==null)
                    {
                        Console.WriteLine("CLOSED "+opened+" elapsed "+(DateTime.UtcNow-start).TotalSeconds);
                        active=false;
                        closed++;
                        if (opened==1) Expect((DateTime.UtcNow-start).TotalMilliseconds>650,"Resumed during an unfinished challenge.");
                        return;
                    }
                    Expect(!active,"Two handoffs at once");
                    active=true;
                    TestDesktop.VerifyGame(s.Window);
                    start=DateTime.UtcNow;
                    opened++;
                    Console.WriteLine("OPEN "+opened+" "+s.Reason);
                    s.Show();
                    if (opened==1) s.Resume(); // Before timer: must wait for native Return.
                    else
                    {
                        var thread=new Thread(()=>{Thread.Sleep(2600);s.Resume();s.Resume();});
                        thread.IsBackground=true;
                        thread.Start();
                    }
                },
                Ask=q=>{
                    Expect(!active,"Automatic prompt while player has control.");
                    asked++;
                    if(q.kind=="screen" && q.options.SequenceEqual(new[]{"Finish"})) return ManualSession.ManualAnswer;
                    if(q.kind=="menu" && q.options.SequenceEqual(new[]{"Stay","Go"})) return ManualSession.ManualAnswer;
                    if(q.kind=="menu" && q.options.SequenceEqual(new[]{"West","East"})) return "1";
                    throw new IOException("Unexpected question "+q.kind+" "+string.Join("/",q.options));
                }
            };
            var saved=RouteEngine.Generate(launch,settings,archive,"1-1",s=>{if(!s.Contains("%"))Console.WriteLine(s);},stop.Token);
            Expect(opened==7 && closed==7 && asked==3,"Expected seven handoffs and three questions.");
            var file=archive.Open(saved,saved.Parts.Single()).Files.Single().Value;
            using var zip=ZipFile.OpenRead(file.Path);
            using var reader=new StreamReader(zip.GetEntry("json").Open());
            var json=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
            var state=((IEnumerable)json["manual_probe"]).Cast<object>().ToArray();
            Expect(((IEnumerable)state[0]).Cast<object>().SequenceEqual(new object[]{"challenge","lantern","native","go","signal","deck","east"}) &&
                (int)state[1]==3 && file.HasPreview,"Wrong state after native interactions.");
            Console.WriteLine("Timed game, native input, user takeover, delayed resume, automatic gain, chosen branch and verified reload passed.");
        }
    }
}
