using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SaveManager
{
    partial class Manager
    {
        int manualPage = 1;
        ManualPages book;
        UniformGrid pageGrid;
        readonly Dictionary<Button,int> pageLinks = new Dictionary<Button,int>();
        readonly Dictionary<Border,int> dropCells = new Dictionary<Border,int>();
        // Never turn filtered-out saves into apparently empty targets.
        bool Paged => sort == SlotSort.Number && tab == 0 && (category == 0 || category == 1) &&
            book != null && book.Problem == null;

        void TurnPage(int page,bool dragging = false)
        {
            if (!Paged || scanning != null || writing || page <= 0 || page == manualPage) return;
            manualPage = page;
            DrawCards(dragging);
        }

        void PickPage()
        {
            var p = Dialog("前往手动存档页",485,402,"输入页码可以前往空白页，也可选择下方已有存档的页。");
            var number = Field(manualPage.ToString());
            number.MaxLength = 10;
            p.Header.Children.Add(Space(number,t:12));
            var pages = new WrapPanel();
            foreach (int entry in book.Used)
            {
                var open = Button($"第 {entry} 页   ·   {book.Count(entry)} 格",() => { p.Close(); TurnPage(entry); });
                pages.Children.Add(Space(open,r:7,b:7));
            }
            p.List.Children.Add(pages);
            var jump = Button("前往",() => {
                int page = SlotEditor.Number(number.Text.Trim());
                p.Close();
                TurnPage(page);
            },"Primary");
            void Validate()
            {
                try { SlotEditor.Number(number.Text.Trim()); jump.IsEnabled = true; }
                catch (InvalidOperationException) { jump.IsEnabled = false; }
            }
            jump.IsDefault = true;
            number.TextChanged += (_,__) => Validate();
            p.Win.Loaded += (_,__) => { number.Focus(); number.SelectAll(); };
            p.Actions.Children.Add(Button("取消",p.Close));
            p.Actions.Children.Add(Space(jump,l:9));
            p.Show();
        }

        DockPanel ManualHeader()
        {
            var header = new DockPanel { Tag = SlotKind.Manual, LastChildFill = true };
            var nav = Row();
            void Link(int n,string arrow = null)
            {
                bool current = n == manualPage;
                var link = Button(arrow == null ? Text(n.ToString(),13,current ? OnPrimary : book.Count(n) > 0 ? Ink : Muted,
                    current || book.Count(n) > 0) :
                    Icon(arrow,Muted,12),() => TurnPage(n),"Plain");
                link.Padding = new Thickness(5,2,5,2);
                link.MinWidth = 30;
                link.MinHeight = 29;
                link.IsEnabled = n > 0;
                if (current) link.Background = Paint(PrimaryFill);
                else if (n > 0) pageLinks.Add(link,n);
                link.ToolTip = n > 0 ? $"第 {n} 页    ·    已用 {book.Count(n)} 格" + (current ? "" : "\n拖动时在此停留可翻页") : null;
                nav.Children.Add(Space(link,l:2));
            }
            Link(manualPage-1,"\uE76B");
            int length = manualPage > 99999 ? 1 : 5;
            int first = (manualPage-1)/length*length+1;
            for (long n = first; n < (long)first+length && n <= int.MaxValue; n++) Link((int)n);
            Link(manualPage < int.MaxValue ? manualPage+1 : 0,"\uE76C");
            var jump = Button(Icon("\uE712",Muted,15),PickPage,"Plain");
            jump.ToolTip = "跳到指定页或查看有存档的页";
            jump.MinHeight = 29;
            jump.Padding = new Thickness(6,3,6,3);
            nav.Children.Add(Space(jump,l:3));
            DockPanel.SetDock(nav,Dock.Right);
            header.Children.Add(nav);
            header.Children.Add(Text("手动存档",17,Ink,true));
            var usage = Text($"{book.Count(manualPage)} / {book.Size}",13,Muted);
            usage.ToolTip = (book.Estimated ? "未读到游戏布局，按已有格号估算。请核对游戏内的每页格数。" :
                "已读取游戏布局。") + "\n这里统计本页占用，包含引擎 sync 里的独立存档。";
            header.Children.Add(Space(usage,l:9,r:14));
            var hint = Text(book.Estimated ? $"每页暂按 {book.Size} 格显示" : "",12,Muted);
            header.ToolTip = "拖到空位可复制或移动，拖到有档的位置可覆盖或交换。悬停在页码上可翻页，按 Esc 取消。";
            header.Children.Add(hint);
            return Space(header,l:1,r:15,b:13);
        }

        Border EmptyCell(int pos)
        {
            bool free = book.Free(manualPage,pos);
            var body = new Grid();
            var outline = new Rectangle { RadiusX = 11, RadiusY = 11, StrokeDashArray = new DoubleCollection { 5,4 } };
            body.Children.Add(outline);
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var sign = Icon(free ? "\uE710" : "\uE72E",free ? "EmptyIcon" : Warning,19);
            sign.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(sign);
            stack.Children.Add(Space(Text($"{manualPage}-{pos}   " + (free ? "空位" : "sync 有档"),14,
                free ? Muted : Warning,true),t:9));
            body.Children.Add(stack);
            var cell = new Border { Child = body, Background = Brushes.Transparent,
                ToolTip = free ? "把存档拖到这里，松开后选择复制或移动。" : "此位置在引擎 sync 中有存档，请切换到相应目录查看。" };
            Highlight(cell,false);
            if (free) dropCells.Add(cell,pos);
            return Space(cell,r:15,b:16);
        }

        void DrawManualPage(StackPanel panel)
        {
            panel.Children.Add(ManualHeader());
            pageGrid = new UniformGrid { Tag = SlotKind.Manual, Columns = book.Columns };
            for (int pos = 1; pos <= book.Size; pos++)
            {
                var slot = book.At(manualPage,pos);
                pageGrid.Children.Add(slot == null ? (UIElement)EmptyCell(pos) : Card(slot));
            }
            panel.Children.Add(pageGrid);
        }

        double SizeManualPage(double space)
        {
            if (pageGrid == null) return 0;
            int columns = Math.Max(1,Math.Min(book.Columns,(int)(space/202)));
            pageGrid.Columns = columns;
            double width = Math.Floor(space/columns)-15;
            // Keep the same geometry when the entire page consists of empty targets.
            pageGrid.MinHeight = Math.Ceiling((double)book.Size/columns)*(Math.Round((width-2)*9/16)+81);
            return width;
        }
    }
}
