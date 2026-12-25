using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SaveManager
{
    partial class Manager
    {
        // An imported guide belongs to this dialog only. Cancel never mutates
        // an earlier draft, its file, or the user's settings.
        sealed class GuideDraft
        {
            internal string Name,Source,Original;
            internal GuidePlan Plan;
        }

        Popup GuideWindow(GuideDraft previous,Action<GuideDraft> accept)
        {
            var p=Dialog("导入文字攻略",950,690,
                "选择文件或在左侧粘贴文字，核对右侧步骤后再使用。要留到下次使用，可以把步骤另存为 TXT。");
            NameScope.SetNameScope(p.Win,new NameScope());
            T Named<T>(T element,string name) where T:FrameworkElement
            {
                p.Win.RegisterName("Guide"+name,element);
                return element;
            }
            string filename=previous?.Name,original=previous?.Original;
            var toolbar=new DockPanel();
            var open=Named(new Button { Content="选择文件…" },"Open");
            var export=Named(new Button { Content="另存步骤…",ToolTip="将右侧步骤另存为新的 TXT 攻略，方便下次直接导入。" },"Export");
            var clear=Named(new Button { Content="清空",Style=(Style)Window.Resources["Plain"] },"Clear");
            var fileLabel=Text("",13,Muted);
            DockPanel.SetDock(clear,Dock.Right);
            toolbar.Children.Add(clear);
            toolbar.Children.Add(open);
            toolbar.Children.Add(Space(export,l:8));
            toolbar.Children.Add(Space(fileLabel,l:12,r:8));
            p.List.Children.Add(Space(toolbar,b:14,r:5));
            var warning=Named(new Expander { Foreground=Paint(Warning) },"Warnings");
            p.List.Children.Add(Space(warning,b:10,r:5));

            var columns=Columns(-1.04,12,-1);
            p.List.Children.Add(Space(columns,r:5));
            var left=new StackPanel();
            var right=new StackPanel();
            In(columns,0,Surface(left));
            In(columns,2,Surface(right));
            var leftTitle=new DockPanel { Height=28 };
            var simplify=Named(new Button { Style=(Style)Window.Resources["Plain"],
                MinHeight=26,Padding=new Thickness(7,2,7,2),Foreground=Paint(Accent) },"Simplify");
            DockPanel.SetDock(simplify,Dock.Right);
            leftTitle.Children.Add(simplify);
            leftTitle.Children.Add(Text("攻略文字",15,Ink,true));
            left.Children.Add(leftTitle);
            var input=Named(Field(""),"Text");
            input.MaxLength=0;
            input.Height=290;
            input.UndoLimit=40;
            input.AcceptsReturn=true;
            input.VerticalContentAlignment=VerticalAlignment.Top;
            input.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            input.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
            input.TextWrapping=TextWrapping.Wrap;
            input.Padding=new Thickness(10);
            input.Loaded+=(_,__)=>{
                // The shared single-line field template hides scrollbars.
                if(input.Template.FindName("PART_ContentHost",input) is ScrollViewer scroll)
                    scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            };
            System.Windows.Automation.AutomationProperties.SetName(input,"可编辑的攻略文字");
            var editor=new Grid();
            editor.Children.Add(input);
            var example=Paragraph("粘贴攻略，或参照下面的例子逐行输入\n\n选择：帮助她\n点击：进门 → 书架\n谜底：1234\n按键：空格\n手动：完成拼图",Muted,14);
            example.VerticalAlignment=VerticalAlignment.Top;
            example.IsHitTestVisible=false;
            editor.Children.Add(Space(example,13,11,13));
            left.Children.Add(Space(editor,t:12));
            left.Children.Add(Space(Paragraph("多条路线时，请只保留要走的那一条。"),t:10));

            var count=Named(Text("识别结果",15,Ink,true),"Count");
            count.Height=28;
            count.Padding=new Thickness(0,3,0,0);
            right.Children.Add(count);
            var rows=Named(new StackPanel {Height=input.Height},"Preview");
            right.Children.Add(Space(rows,t:12));
            var back=Named(new Button { Content="上一页" },"Back");
            var next=Named(new Button { Content="下一页" },"Next");
            var page=Text("",13,Muted);
            page.TextAlignment=TextAlignment.Center;
            var pages=Named(new ComboBox { Height=30,MaxDropDownHeight=224,ToolTip="跳到指定页" },"Page");
            var pager=Columns(69,-1,69);
            foreach(var b in new[]{back,next}) { b.MinHeight=30; b.Padding=new Thickness(5,4,5,4); }
            In(pager,0,back); In(pager,1,page); In(pager,2,next);
            In(pager,1,Space(pages,l:7,r:7));
            right.Children.Add(Space(pager,t:6));
            var hint=Named(Paragraph(""),"Status");
            hint.MaxHeight=44;
            p.Bottom.Children.Add(Space(hint,r:10));
            var confirm=Named(new Button { Content="使用这份攻略",Style=(Style)Window.Resources["Primary"] },"Accept");
            p.Actions.Children.Add(Named(Button("取消",p.Close),"Cancel"));
            p.Actions.Children.Add(Space(confirm,l:8));
            void Status(string text,string color=Muted) => RouteStatus(hint,text,color);

            const int perPage=8;
            int first=0,revision=0;
            bool closed=false,reading=false,parsing=false,refreshing=false;
            GuidePlan plan=null;
            void Locate(GuideStep step)
            {
                // Count source lines, not visual lines created by word wrap.
                string raw=input.Text;
                int start=0,line=1;
                while(start<raw.Length && line<step.Line)
                {
                    char c=raw[start++];
                    if(c!='\r' && c!='\n') continue;
                    if(c=='\r' && start<raw.Length && raw[start]=='\n') start++;
                    line++;
                }
                int end=raw.IndexOfAny(new[]{'\r','\n'},start);
                input.Focus();
                input.Select(start,(end<0 ? raw.Length : end)-start);
                int displayLine=input.GetLineIndexFromCharacterIndex(start);
                if (displayLine>=0) input.ScrollToLine(displayLine);
            }
            void Render()
            {
                rows.Children.Clear();
                int n=plan?.Steps.Length??0;
                if(plan!=null) first=Math.Min(first,Math.Max(0,(n-1)/perPage*perPage));
                back.IsEnabled=n>0 && first>0;
                next.IsEnabled=first+perPage<n;
                int totalPages=(n+perPage-1)/perPage;
                page.Text=n==0 ? "—" : $"{first/perPage+1} / {totalPages}";
                page.Visibility=totalPages>2 ? Visibility.Collapsed : Visibility.Visible;
                pages.Visibility=totalPages>2 ? Visibility.Visible : Visibility.Collapsed;
                if(totalPages>2)
                {
                    refreshing=true;
                    if(pages.Items.Count!=totalPages)
                        pages.ItemsSource=Enumerable.Range(1,totalPages).Select(i=>$"{i} / {totalPages}").ToArray();
                    pages.SelectedIndex=first/perPage;
                    refreshing=false;
                }
                count.Text=n==0 ? "识别结果" : $"已识别 {n} 步";
                if(n==0)
                {
                    var msg=Paragraph(plan==null ? "导入后，这里会按顺序显示要执行的操作。" :
                        "还没有认出可用的步骤。试着在每行开头标明「选择」「点击」「输入」或「手动」。");
                    rows.Children.Add(Space(msg,t:10));
                }
                for(int i=first;i<Math.Min(first+perPage,n);i++)
                {
                    var step=plan.Steps[i];
                    var label=Columns(38,-1);
                    In(label,0,Text((i+1).ToString(),13,Accent,true));
                    In(label,1,Text(step.Summary,14));
                    var row=Button(label,()=>Locate(step),"Plain");
                    row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    row.MinHeight=30;
                    row.Height=34;
                    row.Padding=new Thickness(8,3,8,3);
                    row.ToolTip=$"第 {step.Line} 行   ·   点击定位原文\n{step.Summary}";
                    System.Windows.Automation.AutomationProperties.SetName(row,$"第 {i+1} 步，{step.Summary}");
                    rows.Children.Add(Space(row,b:2));
                }
                export.IsEnabled=confirm.IsEnabled=!reading && n>0;
                clear.IsEnabled=!reading && input.Text.Length>0;
                simplify.IsEnabled=!reading && (original!=null || n>0);
                simplify.Content=original==null ? "只留步骤" : "恢复原文";
                simplify.ToolTip=original==null ? "保留识别到的操作，每行一步。未识别的段落会暂时隐藏。" :
                    "还原整理前的整份文字，放弃整理后的修改。可以用 Ctrl+Z 撤销。";
                example.Visibility=input.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
                fileLabel.Text=filename??"TXT、MD、HTML、DOCX、文字版 PDF   ·   暂不识别扫描图片";
                fileLabel.ToolTip=fileLabel.Text;
                var issues=plan?.Warnings;
                warning.Visibility=issues?.Length>0 ? Visibility.Visible : Visibility.Collapsed;
                warning.Header=issues?.Length>0 ? $"请核对以下 {issues.Length} 条提示" : "";
                warning.Content=issues?.Length>0 ? Space(Paragraph(string.Join("\n",issues),Warning),l:20,t:5) : null;
            }
            back.Click+=(_,__)=>{ if(first>=perPage) first-=perPage; Render(); };
            next.Click+=(_,__)=>{ first+=perPage; Render(); };
            pages.SelectionChanged+=(_,__)=>{
                if(refreshing || pages.SelectedIndex<0) return;
                first=pages.SelectedIndex*perPage;
                Render();
            };

            // Coalesce edits and do not apply a stale parse after a later edit,
            // failed file selection or closed window.
            var delay=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(260) };
            delay.Tick+=async (_,__)=>{
                if(parsing) return;
                delay.Stop();
                if(closed || reading) return;
                int version=revision;
                string raw=input.Text;
                parsing=true;
                try
                {
                    var parsed=await Task.Run(()=>GuidePlan.Parse(raw));
                    if(closed || version!=revision) return;
                    plan=parsed;
                    Render();
                    Status(plan.Steps.Length==0 ? "未识别到步骤，请检查攻略文字。" : "点击步骤可定位原文。修改左侧文字后会自动重新识别。",
                        plan.Steps.Length==0 ? Warning : Muted);
                }
                catch(Exception ex) { if(!closed && version==revision) Status(ex.Message,Danger); }
                finally { parsing=false; }
            };
            void Edited()
            {
                delay.Stop();
                revision++;
                plan=null;
                warning.IsExpanded=false;
                if (input.Text.Length==0) { filename=null;first=0; }
                Render();
                if (input.Text.Length==0) Status("攻略只在本机读取，原文件不会更改。");
                else if (input.Text.Length>2000000) Status("文字超过 200 万字，请分段粘贴。",Danger);
                else { Status("正在识别步骤…",Accent);delay.Start(); }
            }
            input.TextChanged+=(_,__)=>Edited();
            simplify.Click+=(_,__)=>{
                if(reading || closed || (original==null && plan==null)) return;
                string replacement;
                if(original==null)
                {
                    try { replacement=plan.AsText(); }
                    catch(InvalidDataException ex){ Status(ex.Message,Warning);return; }
                    original=input.Text;
                }
                else { replacement=original;original=null; }
                first=0;
                input.SelectAll();
                input.SelectedText=replacement;
                input.Select(0,0);
                input.ScrollToHome();
                Render();
            };
            clear.Click+=(_,__)=>{ original=null;input.Clear();input.Focus(); };
            export.Click+=(_,__)=>{
                if(reading || closed || plan==null || plan.Steps.Length==0)return;
                try
                {
                    string text=plan.AsText();
                    var save=new Microsoft.Win32.SaveFileDialog {
                        Title="将攻略步骤另存为新文件", Filter="文字攻略|*.txt",
                        FileName=(string.IsNullOrWhiteSpace(filename) ? "攻略" : Path.GetFileNameWithoutExtension(filename))+"-步骤.txt",
                        DefaultExt=".txt",AddExtension=true,OverwritePrompt=false
                    };
                    if(save.ShowDialog(p.Win)!=true)return;
                    if(!string.Equals(Path.GetExtension(save.FileName),".txt",StringComparison.OrdinalIgnoreCase))
                    { Status("请使用 .txt 扩展名。",Warning);return; }
                    if(File.Exists(save.FileName)){Status("文件已存在，请换一个新文件名。",Warning);return;}
                    using(var file=new FileStream(save.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using(var writer=new StreamWriter(file,new System.Text.UTF8Encoding(true)))writer.Write(text);
                    Status($"已另存 {plan.Steps.Length} 步。下次可直接导入。",Accent);
                }
                catch(Exception ex){ Status("另存失败。"+ex.Message,Danger); }
            };
            open.Click+=async (_,__)=>{
                if(reading || closed) return;
                var pick=new Microsoft.Win32.OpenFileDialog {
                    Title="打开文字攻略",CheckFileExists=true,Multiselect=false,
                    Filter="文字攻略|*.txt;*.md;*.markdown;*.html;*.htm;*.docx;*.pdf|文本文档|*.txt;*.md;*.markdown|网页文件|*.html;*.htm|Word 文档|*.docx|文字版 PDF|*.pdf"
                };
                try
                {
                    if(pick.ShowDialog(p.Win)!=true) return;
                    reading=true;
                    revision++;
                    delay.Stop();
                    open.IsEnabled=export.IsEnabled=clear.IsEnabled=simplify.IsEnabled=confirm.IsEnabled=false;
                    input.IsReadOnly=true;
                    Status("正在读取文件…",Accent);
                    string path=pick.FileName;
                    string raw=await Task.Run(()=>GuideReader.Read(path));
                    if(closed) return;
                    if(string.IsNullOrWhiteSpace(raw)) throw new InvalidDataException("没有提取到文字，请使用文字版攻略。");
                    first=0;
                    original=null;
                    filename=Path.GetFileName(path);
                    input.Text=raw;
                    input.ScrollToHome();
                    Edited();
                }
                catch(Exception ex)
                {
                    if(closed) return;
                    Status("文件读取失败。"+ex.Message,Danger);
                    if(plan==null && input.Text.Length>0 && input.Text.Length<=2000000) delay.Start();
                }
                finally
                {
                    reading=false;
                    if(!closed)
                    {
                        input.IsReadOnly=false;
                        open.IsEnabled=true;
                        Render();
                    }
                }
            };
            confirm.Click+=(_,__)=>{
                if(reading || closed || plan==null || plan.Steps.Length==0) return;
                accept(new GuideDraft { Name=filename??"粘贴的文字",Source=input.Text,Original=original,Plan=plan });
                p.Close();
            };
            p.Win.Closed+=(_,__)=>{ closed=true; delay.Stop(); };
            if(previous==null) Edited();
            else input.Text=previous.Source;
            return p;
        }

        static string[] GuideLabels(GuidePlan plan) =>
            plan.Steps.Select((s,i)=>$"{i+1}   ·   {s.Summary}").Concat(new[]{"攻略结束"}).ToArray();

        sealed class GuidePositionControls
        {
            internal Action Freeze,Remove;
        }

        // Both selectors point to the next guide step. Updating the guide
        // position never jumps to a different point in the game's story.
        GuidePositionControls GuidePosition(Popup p,Window panel,StackPanel message,GuideSession cursor,string[] steps)
        {
            bool live=true;
            ComboBox Picker() => new ComboBox {
                Height=34,ItemsSource=steps,SelectedIndex=cursor.Position,MaxDropDownHeight=240,
                ToolTip="手动完成了多步时，请选择接下来要执行的一步。这不会改变游戏进度。"
            };
            var main=Picker();
            var tool=Picker();
            panel.RegisterName("GuideNext",tool);
            p.Win.RegisterName("GuideNext",main);
            Grid RowFor(ComboBox combo)
            {
                var row=Columns(74,-1);
                In(row,0,Text("攻略下一步",13,Ink,true));
                In(row,1,combo);
                return Space(row,t:9);
            }
            var header=RowFor(main);
            p.Header.Children.Add(header);
            message.Children.Add(RowFor(tool));
            void SelectStep(ComboBox selected,ComboBox other)
            {
                int i=selected.SelectedIndex;
                if(!live || i<0 || i==other.SelectedIndex) return;
                cursor.Position=i;
                other.SelectedIndex=i;
            }
            main.SelectionChanged+=(_,__)=>SelectStep(main,tool);
            tool.SelectionChanged+=(_,__)=>SelectStep(tool,main);
            return new GuidePositionControls {
                Freeze=()=>{ live=false;main.IsEnabled=tool.IsEnabled=false; },
                Remove=()=>{ live=false;p.Header.Children.Remove(header);p.Win.UnregisterName("GuideNext"); }
            };
        }
    }
}
