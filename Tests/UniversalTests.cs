using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace SaveManager
{
    // Construct the fixture with Tests/Universal/New-UniversalProbe.ps1. An explicit
    // ROUTE_GAME is required so this test can never select a random installed game.
    static class UniversalTests
    {
        static void Require(bool ok,string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        public static void Run(string root)
        {
            try { Generate(root); }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); throw; }
        }

        static void Generate(string root)
        {
            string value = Environment.GetEnvironmentVariable("ROUTE_GAME");
            Require(!string.IsNullOrWhiteSpace(value),"Set ROUTE_GAME to the HarborProbe installation or a specific trusted game.");
            string source = Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar);
            var app = Directory.CreateDirectory(Path.Combine(root,"AppData")).FullName;
            var locations = Discovery.Find(app,new[] { source },false,CancellationToken.None,_ => {});
            var games = Library.Read(locations,app,CancellationToken.None,_ => {});
            var choices = GameLaunch.Choices(games.SelectMany(g => g.Shelves))
                .Where(c => Library.IgnoreCase.Equals(c.Root,source)).ToList();
            var launch = GameLaunch.Best(choices,null);
            Require(launch != null,"Missing or ambiguous launcher for " + source);
            var game = games.Single(g => g.Shelves.Contains(launch.Shelf));
            bool probe = game.Key == "HarborProbe-1797654919" || game.Name == "Harbor Probe";
            Console.WriteLine("Testing " + launch.Exe + " " + launch.Shelf.Where.Version);
            int questions = 0;
            bool testManual=!probe && Environment.GetEnvironmentVariable("QA_HANDOFF")=="1";
            using var stop=new CancellationTokenSource();
            int handoffs=0;
            bool showing=false;
            var inputs = new HashSet<string>();
            var settings = new RouteChoices {
                Generic = true,
                Ask = q => {
                    questions++;
                    string position = string.Join(":",q.at ?? Array.Empty<object>());
                    Console.WriteLine($"Prompt {q.number} {q.kind} at {position}, suggested {q.pick}");
                    if (q.kind == "text")
                    {
                        if (!probe) Require(inputs.Add(position),"同一输入框需要玩家手填内容，自动测试已停止。");
                        return "";
                    }
                    Require(q.kind == "menu" || q.kind == "screen","Unexpected prompt: " + q.kind);
                    Require(q.pick >= 0 && q.pick < q.options.Length,"Recommendation unavailable.");
                    Require(q.reasons.Length == q.options.Length,"Missing option explanations.");
                    Console.WriteLine(string.Join(" | ",q.reasons.Select(r => string.IsNullOrEmpty(r) ? "-" :
                        r.Substring(0,Math.Min(100,r.Length)))));
                    if (!probe)
                    {
                        string Plain(string s) => System.Text.RegularExpressions.Regex.Replace(
                            s??"", @"\{[^{}]{0,80}\}|\s+", " ").Trim();
                        bool Matches(string s,string pattern) => System.Text.RegularExpressions.Regex.IsMatch(
                            Plain(s),pattern,System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (questions<=5)
                            Console.WriteLine("Options: "+string.Join(" | ",q.options.Select(Plain)
                                .Select(s=>s.Substring(0,Math.Min(s.Length,60)))));
                        string context=(q.question??"")+" "+string.Join(" ",q.options);
                        Require(!q.reasons.Contains("需要你自行确认") && !Matches(context,@"18\s*\+|(?:18|21)\s*(?:岁|years?)|(?:over|under|older than|at least)\s*(?:18|21)\b|成年|年龄验证|年满|年龄确认|age\s*(?:check|gate|verif)|legal age|confirm.*\bage\b|password|activation code|购买|口令|密码|激活码"),
                            "需要玩家自主确认，自动测试已停止。");
                        bool Exit(string s) => Matches(s,@"^(?:quit|(?:quit|exit|leave|close) (?:the )?game|(?:return to )?main menu|退出游戏|离开游戏|返回主菜单)[.。!！]?$");
                        if (Exit(q.options[q.pick]))
                        {
                            int proceed=Array.FindIndex(q.options,s=>Matches(s,@"^(?:continue|start(?: game)?|play|继续(?:游戏)?|开始(?:游戏)?)[.。!！]?$"));
                            Require(proceed>=0,"无法确定安全的继续选项，自动测试已停止。");
                            return proceed.ToString();
                        }
                        return q.pick.ToString();
                    }
                    if (q.kind=="screen")
                    {
                        Require(q.number==3 && q.options.SequenceEqual(new[]{"Dock"}),"Hidden or disabled screen actions must not be offered.");
                        return "0";
                    }
                    Require(q.kind == "menu" && q.number == 2,"The simple gain must be automatic.");
                    Require(q.options.SequenceEqual(new[] { "West pier","East pier" }),"Unexpected or locked option.");
                    Require(q.reasons[0].Contains("west_pier") && q.reasons[1].Contains("east_pier"),"Missing route evidence.");
                    // The actual Menu.items index is 2, but the player sees this as choice 1.
                    return "1";
                }
            };
            if(testManual)
            {
                TestDesktop.Check();
                settings.Manual=session=>{
                    showing=session!=null;
                    if (session==null) { Console.WriteLine("Manual mode ended");return; }
                    TestDesktop.VerifyGame(session.Window);
                    handoffs++;
                    Console.WriteLine("HANDOFF "+session.Reason);
                    session.Show();
                    // No confirmation, puzzle response or other action is supplied.
                    stop.CancelAfter(2600);
                };
            }
            var archive = new SnapshotStore(Path.Combine(root,"Snapshots"));
            Snapshot item;
            try {item=RouteEngine.Generate(launch,settings,archive,"1-1",s=>{if(!s.Contains("%"))Console.WriteLine(s);},stop.Token);}
            catch(OperationCanceledException) when(testManual && stop.IsCancellationRequested)
            {
                Require(handoffs==1 && !showing && !archive.List().Any(),"Missing handoff or cancellation cleanup");
                Console.WriteLine("Verified handoff, cancellation, and no save.");
                return;
            }
            if(testManual) throw new Exception("Expected handoff before route ended.");
            var record = archive.List().Single(s => s.Id == item.Id);
            var part = record.Parts.Single();
            var saved = archive.Open(record,part).Files.Single();
            var destination = new RouteInstall(launch,archive.Open(record,part),app);
            if (part.LocalOnly) Require(destination.Targets.All(x => x.Path.StartsWith(launch.Root+"\\")),"custom local folder");
            Console.WriteLine("Resolved restore paths: "+destination.Targets.Length+"  localOnly="+part.LocalOnly);
            Require(record.Favorite && part.Generated && saved.Value.HasPreview,"Missing verified favorite or image.");
            Console.WriteLine($"Verified {saved.Key} {saved.Value.GameVersion} {record.Label}, prompts {questions}");

            if (!probe) return;

            Require(questions == 2 && saved.Key == "1-1-LT1.save" && saved.Value.GameVersion == "1.9.0","Unexpected fixture result.");
            // Read only the synthetic game's JSON save metadata, never the pickle log.
            using var zip = ZipFile.OpenRead(saved.Value.Path);
            var meta = zip.GetEntry("json");
            Require(meta != null && meta.Length < 65536,"Missing or invalid fixture metadata.");
            using var input = new StreamReader(meta.Open());
            var json = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(input.ReadToEnd());
            var state = ((IEnumerable)json["harbor_probe"]).Cast<object>().ToArray();
            Require(state.SequenceEqual(new object[] { 3,"east",true,true }),"Unexpected auto gain, branch, subroutine or ending.");
            Console.WriteLine("Confirmed 3 lanterns, east branch, chart subroutine and final dialogue.");
            // Reopen the real route record. Only write to a disposable second
            // installation in the test root, never the supplied ROUTE_GAME.
            var original=RouteInstall.FromArchive(launch,archive,record,app,game.Shelves);
            Require(original.Targets.Select(s=>s.Path).SequenceEqual(destination.Targets.Select(s=>s.Path)),"Reopened route scope");
            var second=Directory.CreateDirectory(Path.Combine(root,"Second","game")).FullName;
            File.WriteAllText(Path.Combine(second,"options.rpy"),"define config.save_directory = \"HarborProbe-1797654919\"\n"+
                "define config.version = \"1.9.1\"\ndefine gui.file_slot_cols = 3\ndefine gui.file_slot_rows = 2\n");
            var folders=Discovery.Find(app,new[]{second},false,CancellationToken.None,null);
            var scanned=Library.Read(folders,app,CancellationToken.None,null).SelectMany(g=>g.Shelves).ToArray();
            var choice=RouteInstall.Choices(record,app,scanned).Single();
            var plan=RouteInstall.FromArchive(choice.Install,archive,record,app,scanned);
            var expected=new[]{Path.Combine(second,"saves"),Path.Combine(app,"HarborProbe-1797654919")};
            Require(plan.Targets.Select(s=>s.Path).SequenceEqual(expected) && plan.Caution.Length>0,"Expected isolated version with warning");
            var engine=new SyncEngine(Path.Combine(root,"RouteBackups"));
            var batch=plan.Commit(engine,2,3,"route backup",Array.Empty<string>());
            var files=expected.Select(dir=>Path.Combine(dir,"2-3-LT1.save")).ToArray();
            Require(files.All(path=>SaveReader.Read(path).Hash==saved.Value.Hash),"Different generated save");
            engine.Undo(batch.Id);
            Require(files.All(path=>!File.Exists(path)) && archive.Open(record,part).Files.Single().Value.Hash==saved.Value.Hash,
                "Undo must preserve original generated save");
            Console.WriteLine("Reopened generated route, wrote slot 2-3 to isolated second version, and undid both copies.");
        }
    }
}
