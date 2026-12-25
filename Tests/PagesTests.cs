using System;
using System.IO;
using System.Linq;

namespace SaveManager
{
    static class PagesTests
    {
        static void Check(bool ok,string what) { if (!ok) throw new Exception(what); }

        public static void Run(string root)
        {
            var game = Fixtures.Create(root).First();
            var a = game.First;
            var b = game.Second;
            string gui = Path.Combine(b.Where.GameRoot,"game","gui.rpy");
            var choices = Library.Compare(a,b).Where(s => s.Id != "1-2").ToList();
            choices.Add(new Slot { Name = "999999-3-LT1.save" });
            var page = ManualPages.Build(choices,a,b);
            Check(page.Estimated && page.Size == 6 && page.Columns == 3 && page.Count(1) == 5 &&
                page.Used.SequenceEqual(new[] {1,999999}) && page.Count(2) == 0,"sparse pages");
            Check(page.Free(1,2) && page.At(1,3).Id == "1-3" && !page.Free(1,1) && page.Free(2,3) &&
                !page.Free(999999,3) && !page.Free(0,1) && !page.Free(1,7),"stable addresses");
            Check(ManualPages.Build(Array.Empty<Slot>(),a,null).Free(1,1),"blank profile");
            a.Mirror = new Shelf { IsSync = true };
            a.Mirror.Files.Add("1-2-LT33.save",new SaveEntry());
            a.Mirror.Files.Add("1-2-LT34.save",new SaveEntry());
            page = ManualPages.Build(choices,a,b);
            Check(!page.Free(1,2) && page.At(1,2) == null && page.Count(1) == 6,"engine-only saves are not empty");
            a.Mirror.Problem = "denied";
            Check(ManualPages.Build(choices,a,b).Problem != null,"incomplete scan");
            a.Mirror = null;
            File.WriteAllText(gui,"define gui.file_slot_cols = 4\ndefine gui.file_slot_rows = 3\n");
            page = ManualPages.Build(choices,a,b);
            Check(!page.Estimated && page.Size == 12 && page.Columns == 4 && page.Free(1,12),"non-default layout");
            choices.Add(new Slot { Name = "1-1-LT2.save" });
            Check(ManualPages.Build(choices,a,b).Problem != null,"multiple engine versions at same address");
            choices.RemoveAt(choices.Count-1);
            File.AppendAllText(gui,"define config.linear_saves_page_size = 6\n");
            Check(ManualPages.Build(choices,a,b).Problem != null,"custom numbering");
            File.WriteAllText(gui,"define gui.file_slot_cols = 999\ndefine gui.file_slot_rows = 999\n");
            Check(ManualPages.Build(choices,a,b).Problem != null,"unbounded dimensions");
            File.WriteAllText(gui,"define gui.file_slot_cols = 2\ndefine gui.file_slot_rows = 2\n");
            Check(ManualPages.Build(choices,a,b).Problem != null,"existing slots beyond layout");
            var huge = new Slot { Name = "999999999999999-1-LT1.save" };
            Check(ManualPages.Build(new[] {huge},a,null).Problem != null,"overflow");
            Console.WriteLine("Page addresses, blank cells, sparse pages, layout bounds, custom names and mirror reservations passed.");
        }
    }
}
