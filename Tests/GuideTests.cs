using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Text;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace SaveManager
{
    static class GuideTests
    {
        static void Require(bool ok,string message) { if(!ok) throw new Exception(message); }
        static void Match()
        {
            var menu=new RoutePrompt{kind="menu",options=new[]{"Leave","{i}Wait!{/i}"},question="Choose your path"};
            var plan=GuidePlan.Parse("选择：Ignore\n选择：Wait\n手动：自行完成下一步");
            var a=new GuideSession(plan);
            string Take(RoutePrompt p,Func<RoutePrompt,string> fallback) => a.Resolve(p,fallback,_=>{},CancellationToken.None);
            string Unexpected(RoutePrompt q) => throw new Exception(q.GuideHint);
            Require(Take(menu,q=>"0")=="0" && a.Position==0,"Unexpected prompt must not consume guide");
            Require(Take(menu,q=>GuideSession.Skip)=="1" && a.Position==2,"Skip and normalize");
            Require(Take(menu,Unexpected)==ManualSession.ManualAnswer && a.Position==2,"Handoff");
            a.Opened(); Require(a.Position==3,"Manual step");
            Require(Take(menu,q=>"0")=="0","Finished plan must not run ahead");
            a.Position=1;
            menu.options=new[]{"Wait","Wait!"};
            Require(Take(menu,q=>"dup")=="dup" && a.Position==1,"Ambiguous");
            var input=new RoutePrompt{kind="puzzle",options=new[]{""},limit=2,allow="0123456789"};
            a=new GuideSession(GuidePlan.Parse("输入：134"));
            Require(Take(input,Unexpected)==ManualSession.ManualAnswer && a.Position==0,"Input length");
            input.limit=3;
            Require(Take(input,Unexpected)=="134","Input match");
            a=new GuideSession(GuidePlan.Parse("选择：第 2 项"));
            menu.options=new[]{"Wait","Quit game"};
            Require(Take(menu,q=>"confirm")=="confirm" && a.Position==0,"Blocked action");
            menu.options=new[]{"West","East"};
            menu.partial=true;
            Require(Take(menu,q=>"partial")=="partial" && a.Position==0,"Partial list");
            menu.partial=false;
            Require(Take(menu,Unexpected)=="1" && a.Position==1,"Explicit ordinal");
            a=new GuideSession(GuidePlan.Parse("问题：On the hill? ｜ 选择：West"));
            Require(Take(menu,q=>"context")=="context" && a.Position==0,"Wrong context");
            menu.question="On the hill?";
            Require(Take(menu,Unexpected)=="0","Context");
            a=new GuideSession(GuidePlan.Parse("问题：On the hill? ｜ 手动：检查地图"));
            a.Opened();
            Require(a.Position==0,"An unrelated pause consumed a later instruction");
            Require(Take(menu,Unexpected)==ManualSession.ManualAnswer && a.Opened()=="检查地图" && a.Position==1,"Expected handoff");
            a=new GuideSession(GuidePlan.Parse("在向导说出“准备好了！”时点击按钮"));
            var cue=new RoutePrompt{kind="cue",options=new[]{"准备好了","准备好了！"}};
            Require(Take(cue,Unexpected)==ManualSession.ManualAnswer && a.Position==0,"Duplicate timing cue");
            cue.options[0]="等待";
            Require(Take(cue,Unexpected)=="1" && a.Position==0,"Do not consume until a button is seen");
            a=new GuideSession(GuidePlan.Parse("输入：18"));
            Require(Take(new RoutePrompt{kind="text",options=new[]{"Hero"}},q=>"Hero")=="Hero" && a.Position==0,"Not a name");
            Require(Take(new RoutePrompt{kind="menu",options=new[]{"18","32"}},q=>"1")=="1" && a.Position==0,"Not a menu");
            Console.WriteLine("Verified cursor, manual, protected menu, ambiguous choices, partial list, limits and context.");
        }
        public static void Run(string root)
        {
            try {
                GuidePlanTests.Run();
                Match();
                var table=Path.Combine(root,"table.html");
                File.WriteAllText(table,"<table><tr><th>选项</th><th>推荐</th></tr><tr><td>Bad</td><td>否</td></tr><tr><td>Enter</td>\n <td>是</td></tr></table>");
                Require(GuidePlan.Parse(GuideReader.Read(table)).Steps.Single().Text=="Enter","HTML recommendations");
                var document=Path.Combine(root,"table.docx");
                using(var zip=ZipFile.Open(document,ZipArchiveMode.Create))
                using(var writer=new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
                {
                    string Cell(string value)=>"<w:tc><w:p><w:r><w:t>"+value+"</w:t></w:r></w:p></w:tc>";
                    writer.Write("<w:tbl xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:tr>"+
                        Cell("选项")+Cell("推荐")+"</w:tr><w:tr>"+Cell("Bad")+Cell("否")+"</w:tr><w:tr>"+
                        Cell("Enter")+Cell("是")+"</w:tr></w:tbl>");
                }
                Require(GuidePlan.Parse(GuideReader.Read(document)).Steps.Single().Text=="Enter","DOCX recommendations");
                string pdf=Environment.GetEnvironmentVariable("GUIDE_TEST_PDF");
                if(!string.IsNullOrEmpty(pdf)){
                    string raw=GuideReader.Read(pdf);
                    var book=GuidePlan.Parse(raw);
                    Require(book.Steps.Length>0,"PDF contained no instructions");
                    Require(GuidePlan.Parse(book.AsText()).Steps.Length==book.Steps.Length,"PDF steps changed during export");
                    Console.WriteLine("Imported {0} characters, {1} steps, {2} warnings.",raw.Length,book.Steps.Length,book.Warnings.Length);
                }
                Journey(root);
            } catch(Exception e){Console.WriteLine(e);throw;}
        }
        static void Journey(string root)
        {
            string dir=Environment.GetEnvironmentVariable("ROUTE_GAME");
            Require(File.Exists(Path.Combine(dir,"game","script.rpy")) &&
                File.ReadAllText(Path.Combine(dir,"game","script.rpy")).Contains("def guide_fixture_data"),"Use the -Guide fixture.");
            var app=Directory.CreateDirectory(Path.Combine(root,"AppData")).FullName;
            using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(68));
            var shelves=Library.Read(Discovery.Find(app,new[]{dir},false,stop.Token,null),app,stop.Token,null).SelectMany(g=>g.Shelves);
            var launch=GameLaunch.Best(GameLaunch.Choices(shelves),null);
            Require(launch.Shelf.Key=="HarborProbe-1797654919","Expected isolated fixture");
            var archive=new SnapshotStore(Path.Combine(root,"Snapshots"));
            var guide=Path.Combine(root,"Plain.txt");
            File.WriteAllText(guide,"1. 选择：西边\n2. 输入：18\n3. 输入：quartz\n4. 点击：Ring bell\n5. 依次点击：Red → Blue\n6. 按键：空格\n7. 输入：1491\n8. 手动：拼图\n9. 点击：South",new UTF8Encoding(false));
            File.AppendAllText(guide,"\n在向导说出“准备好了！”时点击按钮");
            var plan=GuidePlan.Parse(GuideReader.Read(guide));
            Console.WriteLine(string.Join(" / ",plan.Steps.Select(s=>s.Summary)));
            Require(plan.Steps.Length==11,"Unexpected step count");
            var session=new GuideSession(plan);
            int opened=0,closed=0;
            var settings=new RouteChoices {
                Generic=true,Guide=plan,GuideCursor=session,
                Ask=q=>throw new Exception("Unexpected prompt "+q.kind+" "+q.GuideHint+" "+string.Join("/",q.options)),
                Manual=m=>{
                    if(m==null){closed++;return;}
                    TestDesktop.VerifyGame(m.Window);
                    opened++;
                    Console.WriteLine("HANDOFF "+session.Position+" "+m.Reason);
                    Require(session.Position==9 && opened<=2,"Unexpected handoff");
                    m.Resume();
                }
            };
            var result=RouteEngine.Generate(launch,settings,archive,"1-1",p=>{if(!p.Contains("%"))Console.WriteLine(p);},stop.Token);
            var file=archive.Open(result,result.Parts.Single()).Files.Single().Value;
            using var zip=ZipFile.OpenRead(file.Path);
            using var reader=new StreamReader(zip.GetEntry("json").Open());
            var json=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
            var events=((IEnumerable)json["harbor_guide"]).Cast<object>().ToArray();
            Console.WriteLine("Verified state: "+string.Join(", ",events));
            Require(file.HasPreview && events.SequenceEqual(new object[]{"west","18","quartz","bell","blue","space","open","manual","resumed","south","cue"}),"Incorrect guide result.");
            Require(session.Position==11 && opened==2 && closed==2,"Handoff or cursor");
        }
    }
}
