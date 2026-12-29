using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace SaveManager
{
    partial class Manager
    {
        Popup ChapterWindow(string[] labels, Action<int> choose)
        {
            var p=Dialog("选择要保存的章节",620,Math.Min(612,263+((labels.Length+2)/3)*54),
                "从游戏开头推进到所选章节末尾，读档验证通过后加入收藏。");
            NameScope.SetNameScope(p.Win,new NameScope());
            p.Header.Children.Add(Space(Text($"识别到 {labels.Length} 个章节",13,Muted),t:10));
            var grid=new UniformGrid { Columns=3 };
            p.List.Children.Add(grid);
            int selected=-1;
            var description=Paragraph("请选择一个章节。",Muted);
            var begin=Button("开始生成",()=>{ if (selected>=0) { choose(selected);p.Close(); } },"Primary");
            begin.IsEnabled=false;
            p.Win.RegisterName("ChooseChapter",begin);
            for(int i=0;i<labels.Length;i++)
            {
                int j=i;
                var option=new RadioButton { GroupName="ChapterNumber",Content=labels[i],
                    Style=(Style)Window.Resources["ThemeOption"] };
                p.Win.RegisterName("Chapter"+i,option);
                option.Checked+=(_,__)=>{
                    selected=j;
                    begin.IsEnabled=true;
                    description.Text="将保存到"+labels[j]+"末尾";
                    description.Foreground=Paint(Accent);
                };
                grid.Children.Add(Space(option,r:9,b:10));
            }
            p.List.Children.Add(Space(Paragraph("章节由游戏脚本识别。若路线跳过该章或无法确认章末，将停止生成。",Muted),r:8,t:5));
            p.Bottom.Children.Add(Space(description,r:8));
            p.Actions.Children.Add(Button("取消",p.Close));
            p.Actions.Children.Add(Space(begin,l:8));
            return p;
        }
    }
}
