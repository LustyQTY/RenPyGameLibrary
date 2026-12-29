using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace SaveManager
{
    // Only compiled into TestChapter. Keep the supplied probe untouched.
    internal static partial class RouteEngine
    {
        internal static void CopyChapterProbe(GameLaunch probe,string dest)
        {
            Prepare(probe.Root,dest,_=>{},CancellationToken.None,new RouteHost(probe));
            File.Copy(probe.Exe,Path.Combine(dest,probe.Name));
        }
    }

    static class ChapterTests
    {
        static void Check(bool ok,string reason)
        {
            if (!ok) throw new Exception(reason);
        }

        static string Fixtures([CallerFilePath] string file=null) => Path.Combine(Path.GetDirectoryName(file),"Universal");

        static GameLaunch Stage(string root)
        {
            var source=Environment.GetEnvironmentVariable("ROUTE_GAME");
            Check(!string.IsNullOrWhiteSpace(source),"Set ROUTE_GAME to a fresh New-UniversalProbe.ps1 fixture.");
            source=Path.GetFullPath(source);
            var story=Path.Combine(source,"game");
            RouteEngine.NoLinks(story);
            string[] expected={"options.rpy","script.rpy","gallery.rpy"};
            Check(Directory.GetFileSystemEntries(story).Length==expected.Length &&
                expected.All(name=>File.ReadAllText(Path.Combine(story,name))==File.ReadAllText(Path.Combine(Fixtures(),name))),
                "Only an unmodified HarborProbe is accepted.");
            var dest=Path.GetFullPath(Path.Combine(root,"ChapterProbe"));
            RouteEngine.NoLinks(dest);
            Check(dest.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase) &&
                !Directory.Exists(dest) && !File.Exists(dest),"Expected a new private copy under the test temp directory.");
            var probe=new GameLaunch { Exe=Path.Combine(source,"HarborProbe.exe"),
                Shelf=new Shelf { Where=new Location { GameRoot=source } } };
            RouteEngine.CopyChapterProbe(probe,dest);
            var locations=Discovery.Find(null,new[]{dest},false,CancellationToken.None,null);
            var game=Library.Read(locations,null,CancellationToken.None,null).Single();
            var launch=GameLaunch.Choices(game.Shelves).Single();
            Check(game.Key=="HarborProbe-1797654919" && launch.Root==dest && launch.Name=="HarborProbe.exe",
                "Refusing to edit an unexpected installation.");
            return launch;
        }

        public static void Run(string root)
        {
            var launch=Stage(root);
            var archive=new SnapshotStore(Path.Combine(root,"Snapshots"));
            var script=Path.Combine(launch.Root,"game","script.rpy");
            var story=File.ReadAllText(Path.Combine(Fixtures(),"chapters.rpy"));
            void Play(int? chapter,int marker,bool shortcut=false,bool guided=false,bool auto=false)
            {
                int picked=0;
                var before=archive.List().Count();
                var options=new RouteChoices {
                    Generic=true, Each=chapter!=null && !guided && !auto,
                    Guide=guided ? GuidePlan.Parse("选择：Coast") : null,
                    Ask=q=>{
                        Check(!guided && q.kind=="menu" && q.options.SequenceEqual(new[]{"Coast","Shortcut"}),
                            "Unexpected prompt "+q.kind);
                        return shortcut?"1":"0";
                    }
                };
                if (chapter.HasValue) options.PickChapter=labels=>{
                    Check(++picked==1 && labels.SequenceEqual(new[]{"第 1 章","第 2 章","第 3 章"}),"Incorrect chapter list");
                    return chapter.Value-1; // zero exercises cancellation
                };
                Console.WriteLine($"Chapter {chapter?.ToString()??"default"}, expected marker {marker}");
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
                Snapshot item=null;
                try { item=RouteEngine.Generate(launch,options,archive,"1-1",_=>{},timeout.Token); }
                catch (OperationCanceledException) when(chapter==0 && !timeout.IsCancellationRequested) { }
                catch (Exception ex) when(marker<0 && (ex is IOException || ex is InvalidDataException) && ex.Message.Contains("章"))
                { Console.WriteLine(ex.Message); }
                Check(picked==(chapter.HasValue && marker!=-1?1:0),"Chapter picker called at the wrong time");
                if (marker<=0)
                {
                    Check(item==null && archive.List().Count()==before,"Failure or cancellation archived a save");
                    return;
                }
                var record=archive.List().Single(s=>s.Id==item.Id);
                var part=record.Parts.Single();
                var entry=archive.Open(record,part).Files.Single().Value;
                Check(part.Generated && entry.HasPreview && record.Favorite,"Unverified archive");
                using var zip=ZipFile.OpenRead(entry.Path);
                using var reader=new StreamReader(zip.GetEntry("json").Open());
                var meta=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
                Check((int)meta["harbor_marker"]==marker,"Incorrect chapter boundary: "+meta["harbor_marker"]);
                Console.WriteLine(record.Label+" verified at "+marker);
            }

            Play(1,-1); // the stock fixture has no chapters
            File.WriteAllText(script,story);
            Play(0,0);
            Play(1,12);
            Play(2,21,guided:true);
            Play(2,-2,shortcut:true);
            Play(3,31);
            Play(null,31);

            // A state change after the last line must be present in the save.
            File.WriteAllText(script,story.Replace("    jump chapter_2",
                "    $ harbor_marker = 14\n    scene expression Solid(\"#000\")\n    jump chapter_2"));
            Play(1,14);

            File.WriteAllText(script,Regex.Replace(story,@"chapter_(\d+)", "ep${1}sc1"));
            Play(2,21);

            // Some games call each chapter from a common script.
            var called=story.Replace("    menu:", "    call chapter_1 from _c1\n    call chapter_2 from _c2\n    jump chapter_3\n    menu:")
                .Replace("    jump chapter_2", "    return");
            File.WriteAllText(script,called);
            Play(1,12,auto:true);

            // Score actual engine nodes. A bookkeeping counter must not beat
            // affinity, and a pause must not hide a later gallery unlock.
            File.Copy(Path.Combine(Fixtures(),"scores.rpy"),script,true);
            int menu=0;
            var extraPrompts=new[]{"Keep the captain","Help the captain","Raise the signal","Follow the pilot","Acknowledge the light","Chart B","Keep watch","Watch the beacon"};
            var prefs=new RouteChoices { Generic=true, Ask=q=>{
                int i=menu++;
                if(i>=12) {
                    var names=new[]{"Keep the offer","Collect the bell","Take the pass","Sign the log","Stay aboard","Take a key","Take another key"};
                    Check(i<12+names.Length && q.kind=="menu" && q.options.Length==2 && q.options[1]==names[i-12],
                        "Unexpected deferred prompt "+i+" "+string.Join(" | ",q.options));
                    var reasons=string.Join(" | ",q.reasons);
                    if(i==15) Check(q.suggested==false,"A common destination is not a bonus: "+reasons);
                    else Check(q.suggested==true && q.pick==(i==16?0:1),"Incorrect deferred suggestion "+i+" "+reasons);
                    if(i==12) Check(q.reasons[1].Contains("sailor_points -2"),"Missing later penalty");
                    if(i==13) Check(q.reasons[1].Contains("sailor_points +1"),"Missing propagated reward");
                    if(i==14) Check(q.reasons[1].Contains("回放"),"Conditional menu was not inspected");
                    if(i==17) Check(q.reasons[1].Contains("1/2"),"Missing threshold progress "+reasons);
                    return "1"; // Decline the cove so we can exercise the threshold too.
                }
                if(i==9) {
                    Check(q.kind=="menu" && q.options.Length==3 && q.suggested==false && q.options[1]=="Chart B" && q.options[2]=="Chart E",
                        "A chart ID must not be treated as a reward");
                    return "1";
                }
                Check(q.kind=="menu" && q.options.Length==2 && i<4+extraPrompts.Length,"Unexpected score prompt");
                if (i<3) Check(q.suggested==true && q.pick==1,"Incorrect reward priority "+i);
                if (i==1) Check(q.reasons[1].Contains("captain_aff +2"),"Missed numeric condition");
                if (i==2) Check(q.reasons[1].Contains("预计触发画廊"),"Missed gallery after pause");
                if (i==3) Check(q.suggested==false && q.reasons[0].Contains("captain_aff +2") &&
                    q.reasons[1].Contains("mate_trst +4"),"Equal total must leave the trade-off to the player");
                if (i>=4)
                {
                    var expected=extraPrompts[i-4];
                    Check(q.options[1]==expected,"Expected a confirmation for "+expected);
                    Check(q.suggested==true && q.pick==1,"Expected recommendation: "+expected+" / "+string.Join(" | ",q.reasons));
                    if (i==10) Check(q.reasons[0].Contains("可能关闭路线"),"Skipped an exclusive terminal branch");
                    if (i==11) Check(q.reasons[1].Contains("beacon_points +2"),"Missed the fall-through reward");
                    if (i==8) Check(q.reasons[0].Contains("后续条件可能关闭 harborpath"),"Missed deferred route loss");
                    if (i==6) Check(q.reasons[1].Contains("captain_points +2"),"Missed delayed signal reward");
                }
                return i==3 ? "0" : "1";
            }};
            using var timer=new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var scored=RouteEngine.Generate(launch,prefs,archive,"2-2",_=>{},timer.Token);
            var earned=archive.List().Single(x=>x.Id==scored.Id).Parts.Single().GalleryFields;
            Check(menu==4+extraPrompts.Length+7,"Expected all score confirmations, got "+menu);
            Check(earned!=null && earned.OrderBy(s=>s,StringComparer.Ordinal).SequenceEqual(
                    new[]{"Image harbor_morning","Replay harbor_replay","persistent.gallery_sunrise"}),
                "Unexpected gallery requirements: "+string.Join(", ",earned??new string[0]));
            using (var zip=ZipFile.OpenRead(archive.Open(scored,scored.Parts.Single()).Files.Single().Value.Path))
            using (var reader=new StreamReader(zip.GetEntry("json").Open()))
            {
                var meta=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
                Check(((System.Collections.IEnumerable)meta["watch_scores"]).Cast<int>().SequenceEqual(new[]{5,5,0}),
                    "Wrong scores after reload");
                Check(((System.Collections.IEnumerable)meta["watch_route"]).Cast<object>()
                    .SequenceEqual(new object[]{true,3,0,true}),"Wrong captain route, points, cash or signal after reload");
            }
            Console.WriteLine("Verified gallery, affinity, pause, early exit, counters, ties, route loss, cash and delayed rewards.");

            // Preserve the story but make the filenames the only chapter markers.
            var files=Regex.Split(story.Replace("chapter_","dock_"),@"(?m)(?=^label dock_\d+:)");
            Check(files.Length==4,"Bad fixture split");
            File.WriteAllText(script,files[0]);
            for(int i=1;i<files.Length;i++)
                File.WriteAllText(Path.Combine(launch.Root,"game","chapter_"+i+".rpy"),files[i]);
            Play(2,21);
        }
    }
}
