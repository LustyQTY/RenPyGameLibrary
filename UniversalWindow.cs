using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SaveManager
{
    partial class Manager
    {
        Popup UniversalWindow(GameLaunch install,string slot,bool useGuide=false)
        {
            string version=install.Shelf.Where.Version;
            if (string.IsNullOrWhiteSpace(version)) version="版本未知";
            var p=RouteDialog(install.Shelf.Title,version,"通用路线分析",790,746);
            var flow=new StackPanel();
            flow.Children.Add(Text("如何推进剧情？",16,Ink,true));
            var options=Columns(-1,12,-1,12,-1);
            KeyboardNavigation.SetTabNavigation(options,KeyboardNavigationMode.Once);
            RadioButton Mode(string text,bool selected) => new RadioButton {
                Content=text,IsChecked=selected,Style=(Style)Window.Resources["ThemeOption"],GroupName="Auto"
            };
            var smart=Mode("自动推荐",!useGuide);
            var guided=Mode("按攻略",useGuide);
            var each=Mode("每一步都由我选",false);
            p.Win.RegisterName("AutoSmart",smart);
            p.Win.RegisterName("AutoEach",each);
            p.Win.RegisterName("AutoGuide",guided);
            In(options,0,smart);
            In(options,2,guided);
            In(options,4,each);
            flow.Children.Add(Space(options,t:12));
            var description=Paragraph("");
            flow.Children.Add(Space(description,t:8));
            GuideDraft draft=null;
            var guideRow=new DockPanel();
            var editGuide=new Button();
            var clearGuide=new Button {Content="移除",Style=(Style)Window.Resources["Plain"]};
            p.Win.RegisterName("GuideEdit",editGuide);
            p.Win.RegisterName("GuideRemove",clearGuide);
            var guideLabel=Text("",13,Ink);
            var guideActions=Row(editGuide,Space(clearGuide,l:6));
            DockPanel.SetDock(guideActions,Dock.Right);
            guideRow.Children.Add(guideActions);
            guideRow.Children.Add(Space(guideLabel,r:10));
            flow.Children.Add(Space(guideRow,t:10));
            var until=Columns(148,-1,12,-1);
            KeyboardNavigation.SetTabNavigation(until,KeyboardNavigationMode.Once);
            In(until,0,Text("剧情终点",16,Ink,true));
            var gameEnd=Mode("游戏结束",false);
            gameEnd.GroupName="Destination";
            gameEnd.IsChecked=true;
            var chapter=Mode("指定章节末尾",false);
            chapter.GroupName="Destination";
            p.Win.RegisterName("AutoEnd",gameEnd);
            p.Win.RegisterName("AutoChapter",chapter);
            In(until,1,gameEnd);
            In(until,3,chapter);
            flow.Children.Add(Space(until,t:16));
            var stopHint=Paragraph("");
            flow.Children.Add(Space(stopHint,t:8));
            p.List.Children.Add(Space(Surface(flow,16),r:5));
            var notes=new StackPanel();
            notes.Children.Add(Text("生成之后",16,Ink,true));
            notes.Children.Add(Space(Paragraph("通过读档验证后自动收藏。剧情可写入档位，回放可去「管理画廊」按路线勾选。"),t:7));
            notes.Children.Add(Space(Paragraph("遇到无法处理的互动时会暂停。请在游戏副本中完成操作，再点「继续自动跑」。",Ink),t:7));
            notes.Children.Add(Space(Paragraph("隐藏条件可能影响判断，自动推荐无法保证全局最优。",Warning),t:5));
            p.List.Children.Add(Space(Surface(notes,16),t:12,r:5));
            RouteSource(p.List,install.Exe,"一份游戏副本的空间");
            var status=Paragraph("");
            status.MaxHeight=66;
            p.Win.RegisterName("AutoStatus",status);
            p.Bottom.Children.Add(Space(status,r:8));
            var close=new Button { Content="取消" };
            var begin=new Button { Content="开始生成",Style=(Style)Window.Resources["Primary"] };
            p.Win.RegisterName("AutoCancel",close);
            p.Win.RegisterName("AutoStart",begin);
            p.Actions.Children.Add(close);
            p.Actions.Children.Add(Space(begin,l:8));
            void RefreshMode()
            {
                bool guide=guided.IsChecked==true, manual=each.IsChecked==true;
                string mode=guide ? "按攻略" : manual ? "每步手动" : "自动推荐";
                description.Text=guide ? "按顺序匹配选项、谜底和小游戏操作。没有把握时暂停，由你选择或接管。" :
                    manual ? "遇到多个可选项时暂停，先看预计影响，再决定怎么走。" :
                    "优先避开提前结局，再比较能触发的画廊、好感等人物属性。分支互斥或判断不清时由你选。";
                guideRow.Visibility=guide ? Visibility.Visible : Visibility.Collapsed;
                clearGuide.Visibility=draft==null ? Visibility.Collapsed : Visibility.Visible;
                editGuide.Content=draft==null ? "导入或粘贴攻略" : "查看与校对";
                guideLabel.Text=draft==null ? "支持 TXT、MD、HTML、DOCX 和文字版 PDF" :
                    $"{draft.Plan.Steps.Length} 步   ·   {draft.Name}";
                guideLabel.ToolTip=guideLabel.Text;
                bool choose=chapter.IsChecked==true;
                begin.Content=choose ? "读取章节并选择" : "开始生成";
                stopHint.Text=choose ? "先从游戏副本识别章节，选好后再从头推进。若路线跳过该章，将停止生成。" :
                    "从头推进，尝试在当前路线的最后一句对白存档。提前结局也可能触发存档。";
                begin.IsEnabled=!guide || draft!=null;
                RouteStatus(status,begin.IsEnabled ? $"{mode}   ·   收藏为手动档 {slot}，不会自动写入游戏" :
                    "请先导入攻略并核对步骤。",Muted);
            }
            foreach(var option in new[]{smart,guided,each,gameEnd,chapter}) option.Checked+=(_,__)=>RefreshMode();
            editGuide.Click+=(_,__)=>{
                var editor=GuideWindow(draft,value=>draft=value);
                editor.Win.Owner=p.Win;
                editor.Show();
                RefreshMode();
            };
            clearGuide.Click+=(_,__)=>{draft=null;RefreshMode();};
            RefreshMode();
            CancellationTokenSource active=null;
            ManualSession current=null;
            Action dismiss=null;
            void EndManual()
            {
                current=null;
                var release=dismiss;
                dismiss=null;
                release?.Invoke();
            }
            void Stop()
            {
                if (active==null) { p.Close();return; }
                if (active.IsCancellationRequested) return;
                close.IsEnabled=false;
                RouteStatus(status,"正在停止本次生成…",Muted);
                active.Cancel();
                EndManual();
            }
            close.Click+=(_,__)=>Stop();
            p.Win.Closing+=(_,e)=>{if (active!=null) {e.Cancel=true;Stop();}};
            begin.Click+=async (_,__)=>{
                if (writing || scanning!=null || active!=null || !begin.IsEnabled) return;
                using var source=new CancellationTokenSource();
                active=source;
                writing=true;
                begin.IsEnabled=flow.IsEnabled=false;
                close.Content="停止生成";
                begin.Content="生成中…";
                RouteStatus(status,"正在准备独立副本…",Accent);
                var plan=guided.IsChecked==true ? draft?.Plan : null;
                var cursor=plan==null ? null : new GuideSession(plan);
                var steps=plan==null ? null : GuideLabels(plan);
                var choices=new RouteChoices {
                    Generic=true, Each=each.IsChecked==true, Guide=plan, GuideCursor=cursor,
                    PickChapter=chapter.IsChecked==true ? labels=>p.Win.Dispatcher.Invoke(()=>{
                        source.Token.ThrowIfCancellationRequested();
                        if (active!=source || !p.Win.IsVisible) return -1;
                        int selected=-1;
                        var picker=ChapterWindow(labels,i=>selected=i);
                        picker.Win.Owner=p.Win;
                        RouteStatus(status,"请在列表中选择要保存的章节。",Accent);
                        picker.Show();
                        return selected;
                    }) : null,
                    Manual=session=>p.Win.Dispatcher.Invoke(()=>{
                        if (active!=source || source.IsCancellationRequested || !p.Win.IsVisible) return;
                        if (ReferenceEquals(session,current)) return;
                        EndManual();
                        if (session==null)
                        {
                            RouteStatus(status,"正在继续自动游玩…",Accent);
                            return;
                        }
                        current=session;
                        var controls=ManualControls(p,status,begin,session.Reason,session.Show,session.Resume,Stop,cursor,steps);
                        dismiss=controls.Dismiss;
                        controls.Panel.Show();
                    }),
                    Ask=q=>p.Win.Dispatcher.Invoke(()=>{
                        source.Token.ThrowIfCancellationRequested();
                        EndManual();
                        string reply=null;
                        RouteStatus(status,"已暂停，等待你在弹窗中选择或输入…",Accent);
                        var choice=BranchWindow(q,v=>reply=v);
                        choice.Win.Owner=p.Win;
                        choice.Show();
                        if (reply==null) Stop();
                        else if (reply==ManualSession.ManualAnswer) RouteStatus(status,"正在切换到游戏副本…",Accent);
                        return reply;
                    })
                };
                IProgress<string> report = new Progress<string>(s=>{
                    if(active==source && current==null && !source.IsCancellationRequested) RouteStatus(status,s,Accent);
                });
                Snapshot saved=null;
                try
                {
                    saved=await Task.Run(()=>RouteEngine.Generate(install,choices,snapshots,slot,report.Report,source.Token));
                    EndManual();
                    if (p.Win.IsVisible) RouteResult(p,install,slot,saved,status);
                }
                catch (OperationCanceledException) { RouteStatus(status,"本次生成已取消。",Muted); }
                catch (Exception ex)
                {
                    RouteStatus(status,saved==null ? ex.Message : "存档已保存，请到「收藏与快照」查看。"+ex.Message,Danger);
                }
                finally
                {
                    EndManual();
                    active=null;writing=false;
                    close.Content=saved==null ? "取消" : "关闭";
                    close.IsEnabled=true;
                    begin.Content=chapter.IsChecked==true ? "读取章节并选择" : "开始生成";
                    begin.IsEnabled=flow.IsEnabled=saved==null;
                }
            };
            return p;
        }

        // Keep both sets of buttons bound to this handoff only. Closing the tool
        // window leaves the controls on the generation dialog available.
        (Window Panel,Action Dismiss) ManualControls(Popup p,TextBlock status,Button begin,string reason,
            Action show,Action resume,Action stop,GuideSession cursor=null,string[] steps=null)
        {
            var area=SystemParameters.WorkArea;
            double width=Math.Min(360,area.Width-24);
            var panel=new Window {
                Owner=p.Win,Title="手动接管  ·  Ren’Py 游戏库",ShowActivated=false,ShowInTaskbar=false,
                WindowStyle=WindowStyle.ToolWindow,ResizeMode=ResizeMode.NoResize,Topmost=true,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=area.Right-width-12,Top=area.Top+12,
                Width=width,SizeToContent=SizeToContent.Height,MaxHeight=Math.Min(cursor==null ? 250 : 325,area.Height*.6),
                Background=Paint("DialogFill"),Foreground=Paint(Ink),Resources=Window.Resources,
                FontFamily=Window.FontFamily,FontSize=14,UseLayoutRounding=true
            };
            NameScope.SetNameScope(panel,new NameScope());
            panel.SourceInitialized+=(_,__)=>ApplyTitleBar(panel);
            panel.KeyDown+=(_,e)=>{if (e.Key==Key.Escape) panel.Close();};
            bool live=true,requested=false,closed=false;
            panel.Closed+=(_,__)=>closed=true;
            var outer=new DockPanel { Margin=new Thickness(13,11,13,12) };
            panel.Content=outer;
            var message=new StackPanel();
            var instruction=Paragraph("在游戏副本中完成当前操作，再点「继续自动跑」。",Ink,14);
            message.Children.Add(instruction);
            if (!string.IsNullOrWhiteSpace(reason))
                message.Children.Add(Space(Paragraph(reason,Muted),t:5));
            var position=cursor==null ? null : GuidePosition(p,panel,message,cursor,steps);
            message.Children.Add(Space(Paragraph("关闭小窗后，仍可在生成页继续。",Muted,12),t:5));
            var actions=Columns(-1,6,-1,6,-1.25);
            DockPanel.SetDock(actions,Dock.Bottom);
            outer.Children.Add(Space(actions,t:10));
            outer.Children.Add(new ScrollViewer { Content=message,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            begin.Visibility=Visibility.Collapsed;
            RouteStatus(status,"请在游戏副本中完成操作，再点「继续自动跑」。"+reason,Accent);
            void ShowGame()
            {
                if (!live) return;
                show();
            }
            var showMain=Button("显示游戏",ShowGame);
            var showPanel=Button("显示游戏",()=>{if (!closed) ShowGame();});
            var nextMain=new Button { Content="继续自动跑",Style=(Style)Window.Resources["Primary"] };
            var nextPanel=new Button { Content="继续自动跑",Style=(Style)Window.Resources["Primary"] };
            var stopPanel=Button("停止生成",()=>{if (live && !closed) stop();},"Plain");
            void Resume()
            {
                if (!live || requested) return;
                requested=true;
                position?.Freeze();
                nextMain.IsEnabled=nextPanel.IsEnabled=false;
                nextMain.Content=nextPanel.Content="等待切换";
                instruction.Text="请继续在游戏中完成当前互动，结束后会自动接着跑。";
                RouteStatus(status,instruction.Text,Accent);
                resume();
            }
            nextMain.Click+=(_,__)=>Resume();
            nextPanel.Click+=(_,__)=>{if (!closed) Resume();};
            p.Actions.Children.Add(Space(showMain,l:8));
            p.Actions.Children.Add(Space(nextMain,l:8));
            panel.RegisterName("ManualShow",showPanel);
            panel.RegisterName("ManualResume",nextPanel);
            panel.RegisterName("ManualStop",stopPanel);
            foreach (var button in new[] { stopPanel,showPanel,nextPanel })
                button.Padding=new Thickness(5,7,5,7);
            In(actions,0,stopPanel);
            In(actions,2,showPanel);
            In(actions,4,nextPanel);
            void Dismiss()
            {
                if (!live) return;
                live=false;
                position?.Remove();
                p.Actions.Children.Remove(showMain);
                p.Actions.Children.Remove(nextMain);
                begin.Visibility=Visibility.Visible;
                if (!closed) panel.Close();
            }
            return (panel,Dismiss);
        }

        Popup BranchWindow(RoutePrompt q,Action<string> reply)
        {
            bool input=q.kind=="text", screen=q.kind=="screen";
            var p=Dialog(input ? "游戏需要输入" : screen ? "选择下一步操作" : "选择剧情分支",720,input ? 380 : 530,
                input ? "生成已暂停，提交后继续游玩。" : $"第 {q.number} 次选择   ·   共 {q.options.Length} 项，选一项继续游玩");
            if (!string.IsNullOrWhiteSpace(q.GuideHint) || q.GuideSkip)
            {
                var guide=new DockPanel();
                if (q.GuideSkip)
                {
                    var skip=Button("跳过攻略这一步",()=>{reply(GuideSession.Skip);p.Close();});
                    NameScope.SetNameScope(p.Win,new NameScope());
                    p.Win.RegisterName("GuideSkip",skip);
                    skip.ToolTip="跳过当前攻略步骤，用下一步重新匹配这里的选项。";
                    DockPanel.SetDock(skip,Dock.Right);
                    guide.Children.Add(Space(skip,l:8));
                }
                guide.Children.Add(Paragraph((q.GuideHint??"攻略未能匹配，请手动选择。")+
                    (q.GuideSkip ? "\n手动选择会保留这一步，跳过后会用下一步重新匹配。":""),Ink));
                p.List.Children.Add(Space(Box(guide,Lilac,8,new Thickness(12,10,12,10)),b:12));
            }
            string Clean(string value) => Regex.Replace(value??"", @"\{[^{}\r\n]{0,90}\}","").Trim();
            string question=Clean(q.question);
            if (question.Length>0)
                p.List.Children.Add(Space(Paragraph(question,Ink,16),b:14));
            void ShowSource()
            {
                if (q.at==null || q.at.Length==0) return;
                var source=Text("脚本位置   ·   "+string.Join("   ·   ",q.at),12,Muted);
                source.ToolTip=source.Text;
                p.List.Children.Add(Space(source,t:6));
            }
            p.Actions.Children.Add(Button("停止生成",p.Close));
            var manual=Button("在游戏中操作",()=>{reply(ManualSession.ManualAnswer);p.Close();});
            manual.ToolTip="在游戏副本中完成这一步，随后可以继续自动跑。";
            p.Actions.Children.Add(Space(manual,l:8));
            if (input)
            {
                var field=Field(q.options[0]??"");
                field.MaxLength=128;
                p.List.Children.Add(field);
                p.List.Children.Add(Space(Paragraph("可以保留默认值。内容将提交给游戏副本，请勿输入密码等敏感信息。"),t:10));
                ShowSource();
                var feedback=Paragraph("",Danger);
                p.Bottom.Children.Add(Space(feedback,r:8));
                var send=Button("继续",()=>{ reply(field.Text); p.Close(); },"Primary");
                send.IsDefault=true;
                p.Win.Loaded+=(_,__)=>{if (p.Win.ShowActivated) field.Focus();field.SelectAll();};
                void Validate()
                {
                    send.IsEnabled=field.Text.Length<=field.MaxLength && !field.Text.Any(c=>char.IsControl(c)||"{}[]".Contains(c));
                    feedback.Text=send.IsEnabled ? "" : "最多 128 字，不能包含方括号、花括号或控制字符。";
                }
                Validate();
                field.TextChanged+=(_,__)=>Validate();
                p.Actions.Children.Add(Space(send,l:8));
                return p;
            }
            if (screen)
                p.List.Children.Add(Space(Paragraph("这里只列出能确认可点击的剧情按钮。图片按钮会显示跳转标签或返回值，其他界面操作可能未列出。",Warning),b:12));
            // Separate internal script identifiers from estimated effects without discarding either.
            (string detail,string effects) Evidence(string value)
            {
                string[] parts=(value??"").Split(new[]{" · "},StringSplitOptions.RemoveEmptyEntries);
                bool IsName(string part) => Regex.IsMatch(part,@"^[a-zA-Z_][a-zA-Z0-9_.]*$");
                var marks=parts.Where(IsName).ToArray();
                if (marks.Length==0) return (value,value);
                string effects=string.Join("   ·   ",parts.Where(part=>!IsName(part)));
                string detail=(effects.Length==0 ? "" : effects+"   ·   ")+"脚本标记 "+string.Join("、",marks);
                return (detail,effects);
            }
            var evidence=q.reasons.Select(Evidence).ToArray();
            bool hasSuggestion=!screen && q.suggested!=false && evidence.Length>1 && evidence.Count(row=>row.effects==evidence[q.pick].effects)==1;
            for(int i=0;i<q.options.Length;i++)
            {
                int choice=i;
                var row=new StackPanel();
                string label=Clean(q.options[i]);
                bool suggested=hasSuggestion && i==q.pick;
                var title=Paragraph(label.Length==0 ? "选项 "+(i+1) : label,suggested ? Accent : Ink,15);
                if (suggested)
                {
                    var heading=new DockPanel();
                    heading.Children.Add(Space(Box(Text("建议",12,Accent,true),Lilac,5,new Thickness(7,2,7,2)),r:8));
                    heading.Children.Add(title);
                    row.Children.Add(heading);
                }
                else row.Children.Add(title);
                string detail=screen ? q.reasons[i] : evidence[i].detail;
                if (!string.IsNullOrWhiteSpace(detail) && detail!="界面跳转 · "+label)
                    row.Children.Add(Space(Paragraph(detail,Muted,13),t:4));
                var button=Button(row,()=>{reply(choice.ToString());p.Close();});
                System.Windows.Automation.AutomationProperties.SetName(button,(suggested?"建议，":"")+title.Text);
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Padding=new Thickness(14,11,14,11);
                p.List.Children.Add(Space(button,r:6,b:10));
            }
            ShowSource();
            p.Bottom.Children.Add(Space(Paragraph(screen ? "找不到所需按钮？点「在游戏中操作」。" :
                q.reasons.Any(r=>r!=null && (r.StartsWith("本次已选") || r.StartsWith("本次尚未选择"))) ? "再次遇到此问题，已标明本次路线中的选择记录。" :
                hasSuggestion ? "优先避开提前结局，再比较可识别的画廊和人物属性。" :
                "未能区分各项收益，请按自己的偏好选择。"),r:8));
            return p;
        }
    }
}
