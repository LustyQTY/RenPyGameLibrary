using System;
using System.Linq;
using System.IO;
using System.Threading;

namespace SaveManager
{
    static class GalleryTests
    {
        public static void Run(string root)
        {
            try { RouteEngine.TestAlbum(root); }
            catch (Exception e) { Console.WriteLine(e.Message); throw; }
        }
    }
    internal static partial class RouteEngine
    {
        internal static void TestAlbum(string root)
        {
            var source=Environment.GetEnvironmentVariable("ROUTE_GAME");
            var token=CancellationToken.None;
            string app=Directory.CreateDirectory(Path.Combine(root,"AppData","RenPy")).FullName;
            GameLaunch Select(string dir)
            {
                var locations=Discovery.Find(app,new[]{dir},false,token,null);
                var shelves=Library.Read(locations,app,token,null).SelectMany(g=>g.Shelves);
                return GameLaunch.Best(GameLaunch.Choices(shelves),null) ?? throw new Exception("missing installation");
            }
            var selected=Select(source);
            var host=new RouteHost(selected);
            var sync=new SyncEngine(Path.Combine(root,"backups"));
            void Progress(string text) { if(!text.Contains("%")) Console.WriteLine(text); }
            var probe=selected.Shelf.Key=="HarborProbe-1797654919";
            if (!probe)
            {
                // Real games: never call Resolve or the commit routine. Even the
                // per-item readback and relock use a disposable profile.
                using var work=new RouteWorkspace(source,Progress);
                Prepare(source,work.Game,Progress,token,host);
                var report=AnalyzeGallery(work,host,Progress,token);
                Console.WriteLine("Catalog "+report.count+"   "+report.reason);
                if (selected.Shelf.Key==StrayProfile.Id)
                    foreach(int i in Enumerable.Range(50,9))
                        if (!report.entries.Any(e=>e.fields.Contains("Replay G"+i) && e.fields.Contains("persistent.g_"+i+"_unlock")))
                            throw new Exception("Missing "+i);
                if (!report.verified) return;
                Console.WriteLine("Entries "+report.entries.Length+" "+string.Join(" / ",report.entries.GroupBy(e=>e.kind).Select(g=>g.Key+" "+g.Count())));
                var all=new GallerySelection{fields=report.fields};
                var unlocked=AnalyzeGallery(work,host,Progress,token,null,false,report,all);
                if (unlocked.enabled.Length!=report.count) throw new Exception("unlock all");
                var first=report.entries.First().fields;
                var partial=AnalyzeGallery(work,host,Progress,token,null,true,unlocked,new GallerySelection{fields=first,relock=true});
                if (partial.enabled.Length!=report.count-first.Length || partial.enabled.Intersect(first).Any()) throw new Exception("partial relock");
                var locked=AnalyzeGallery(work,host,Progress,token,null,true,partial,new GallerySelection{fields=report.fields,relock=true});
                if (locked.enabled.Length!=0) throw new Exception("relock all");
                Console.WriteLine("Verified all unlock, selective relock and complete relock on isolated profile.");
                return;
            }
            // Never commit even to the fixture's original folder. Make an isolated installation.
            string test=Path.Combine(root,"Temp","HarborProbe");
            Prepare(source,test,Progress,token,host);
            File.Copy(selected.Exe,Path.Combine(test,selected.Name));
            var install=Select(test);
            string original=Path.Combine(app,install.Shelf.Key,"persistent");
            Directory.CreateDirectory(Path.GetDirectoryName(original));
            using (var work=new RouteWorkspace(test,Progress))
            {
                Prepare(test,work.Game,Progress,token,host);
                Script(work,"seed",@"init 999 python hide:
    import renpy as engine
    def seed():
        engine.game.persistent.harbor_note = 'keep this'
        engine.exports.save_persistent()
        engine.exports.quit()
    engine.config.start_callbacks.insert(0,seed)");
                Execute(work,host,Progress,token,profile:app);
                File.Copy(Path.Combine(Savedir(work),"persistent"),original);
            }
            string digest=SyncEngine.Digest(original);
            string local=Path.Combine(test,"game","saves","persistent");
            Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(original),"sync"));
            var result2=ChangeGallery(install,app,sync,Array.Empty<string>(),(g,paths)=>{
                Console.WriteLine("Probe: "+string.Join(", ",g.fields));
                if (paths.Length!=3 || g.fields.Length!=9 || g.fields.Any(k=>k.Contains("free") || k.Contains("premium") || k.Contains("unused")) ||
                    !g.entries.Any(e=>e.fields.Contains("Replay harbor_ticket") && e.fields.Contains("persistent.gallery_ticket")) ||
                    !g.entries.Any(e=>e.fields.Length==2 && e.fields.Contains("persistent.cg_slots[0]")))
                    throw new Exception("Wrong gallery catalog or shared conditions");
                return new GallerySelection {fields=g.fields};
            },Progress,token);
            if (!result2.verified || SyncEngine.Digest(original)==digest || SyncEngine.Digest(original)!=SyncEngine.Digest(local))
                throw new Exception("merge did not restore the gallery to both copies");
            using (var work=new RouteWorkspace(test,Progress))
            {
                Prepare(test,work.Game,Progress,token,host);
                File.Copy(original,Path.Combine(Savedir(work),"persistent"));
                Script(work,"check",@"init 999 python hide:
    import renpy as engine
    def check():
        data=engine.game.persistent
        ok=data.harbor_note=='keep this' and data.gallery_sunrise and engine.exports.seen_label('harbor_replay') and engine.exports.seen_image('harbor_morning')
        ok=ok and data.cg_slots==[1,1] and data.gallery_flags=={'pier':True,'keep':True} and 'pearl' in data.gallery_seen
        ok=ok and not data.gallery_unused and not data.gallery_premium and engine.exports.seen_audio('audio/harbor_fixture.ogg')
        engine.exports.quit(status=0 if ok else 7)
    engine.config.start_callbacks.insert(0,check)");
                Execute(work,host,Progress,token,profile:app);
            }
            var unlockedDigest=SyncEngine.Digest(original);
            var prior=sync.History().Single().Id;
            var relocked=ChangeGallery(install,app,sync,Array.Empty<string>(),(g,paths)=>
                new GallerySelection{fields=g.entries.Single(e=>e.fields.Contains("persistent.cg_slots[0]")).fields,relock=true},Progress,token);
            if (relocked.changed!=1 || relocked.enabled.Length!=7 || relocked.enabled.Contains("persistent.cg_slots[0]") ||
                SyncEngine.Digest(original)!=SyncEngine.Digest(local) ||
                SyncEngine.Digest(Path.Combine(Path.GetDirectoryName(original),"sync","persistent"))!=SyncEngine.Digest(local))
                throw new Exception("Selective relock failed");
            sync.Undo(sync.History().Single(x=>x.Id!=prior).Id);
            if (SyncEngine.Digest(original)!=unlockedDigest) throw new Exception("relock undo");
            sync.Undo(prior);
            if (File.Exists(local) || SyncEngine.Digest(original)!=digest) throw new Exception("gallery undo");
            var single=ChangeGallery(install,app,sync,Array.Empty<string>(),(g,paths)=>
                new GallerySelection{fields=g.entries.Single(e=>e.fields.Contains("Replay harbor_ticket")).fields},Progress,token);
            if(single.changed!=1 || single.enabled.Length!=2 || !single.enabled.Contains("persistent.gallery_ticket"))
                throw new Exception("partial unlock");
            var current=SyncEngine.Digest(original);
            var noop=ChangeGallery(install,app,sync,Array.Empty<string>(),(g,paths)=>
                new GallerySelection{fields=g.enabled},Progress,token);
            if (noop.changed!=0 || current!=SyncEngine.Digest(original)) throw new Exception("idempotent unlock");
            Console.WriteLine("Album signed reload, unrelated profile settings, native locations, byte-for-byte undo passed.");
        }
    }
}
