using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SaveManager
{
    // A plan contains data only. No expression or code from a guide is evaluated.
    internal sealed class GuideStep
    {
        public string Kind { get; }
        public string Text { get; }
        public string Context { get; }
        public int Line { get; }
        public int Index { get; }

        internal GuideStep(string kind, string text, string context, int line, int index = 0)
        {
            Kind=kind;
            Text=text;
            Context=context ?? "";
            Line=line;
            Index=index;
        }

        string Label => Kind=="input" ? "输入" : Kind=="click" ? "点击" :
            Kind=="manual" ? "手动" : Kind=="key" ? "按键" : "选择";
        string Value => Index>0 ? "第 "+Index+" 项" : Text;
        public string Summary => (Context=="" ? "" : Context+"  ·  ")+Label+"  "+Value;

        // Explicit quoting keeps a literal "2", "A → B", or "Press Enter"
        // from turning into a different instruction when the user edits a plan.
        static string Quote(string s) => "\""+s.Replace("\"","\"\"")+"\"";
        public string ToLine() => (Context=="" ? "" : "问题："+Quote(Context)+" ｜ ")+
            Label+"："+(Index>0 ? Value : Quote(Text));
    }

    internal sealed class GuidePlan
    {
        public GuideStep[] Steps { get; }
        public string[] Warnings { get; }
        GuidePlan(List<GuideStep> steps, List<string> warnings)
        {
            Steps=steps.ToArray();
            Warnings=warnings.ToArray();
        }
        internal string AsText()
        {
            var lines=Steps.Select(s=>s.ToLine()).ToArray();
            var text=string.Join(Environment.NewLine,lines);
            if(text.Length>2000000)throw new InvalidDataException("整理后的文字过长，请分段处理。");
            if(!Parse(text).Steps.Select(s=>s.ToLine()).SequenceEqual(lines))
                throw new InvalidDataException("部分步骤重新导入时会改变，请核对引号和分隔符。原文已保留。");
            return text;
        }
        internal static GuidePlan Parse(string text)
        {
            if ((text?.Length ?? 0)>2000000) throw new InvalidDataException("攻略超过 200 万字，请分章节导入。");
            try { return new Parser().Read(text ?? ""); }
            catch (RegexMatchTimeoutException)
            {
                throw new InvalidDataException("攻略内有难以识别的长句，请按步骤分行后再试。");
            }
        }

        sealed class Parser
        {
            readonly List<GuideStep> steps=new List<GuideStep>();
            readonly List<string> notes=new List<string>();
            int skipped;
            const int StepLimit=5000;

            static Regex Pattern(string expression) => new Regex(expression,
                RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(250));

            const string Quoted = "(?:\"(?:[^\"]|\"\")*\"|「[^」]*」|『[^』]*』|“[^”]*”|‘[^’]*’|'[^']*')";
            const string Mark = @"(?:√|✅|✓|✔|(?:\[|【|（|\()\s*(?:x|推荐|推荐选项|建议|优先|正确|最佳|首选|最优|最优选择|recommended|best|correct)\s*(?:\]|】|）|\)))";
            const string Choose = @"(?:推荐顺序|推荐选择|推荐选项|建议选择|正确选项|最佳选择|首选|选择|选中|选项|选|推荐|建议|pick\b|select\b|choose\b|choice\b|option\b|recommended\b)";
            const string Input = @"(?:请输入|输入|填入|填写|答案|谜底|解谜答案|正确答案|(?:保险箱|箱子|门锁|开门|谜题|数字)?密码|口令|answer\b|input\b|enter\b|type\b|code\b|combination\b)";
            const string Click = @"(?:点击|单击|点选|按下按钮|点(?![数.。…])|click\b|tap\b|press\s+button\b)";
            const string Key = @"(?:按键|按下|按|键盘|press\b|key\b)";
            const string Manual = @"(?:手动接管|手动操作|手动|自行操作|manual\b|take\s+over\b)";
            const string Sequence = @"(?:依次|按顺序|按以下顺序|顺序|逐个|分别|先|再|然后|接着|最后|in\s+order\b|then\b|next\b)";
            const string Action = "(?<op>"+Choose+"|"+Input+"|"+Click+"|"+Key+"|"+Manual+")";
            static readonly Regex instruction=Pattern(@"^(?<seq>"+Sequence+@"\s*)?"+Action+@"\s*(?:(?:是|为|is\b)(?=[:：\s0-9]))?\s*[:：=]?\s*(?<value>.*)$");
            static readonly Regex input=Pattern("^"+Input+"$"), click=Pattern("^"+Click+"$"),
                key=Pattern("^"+Key+"$"), manual=Pattern("^"+Manual+"$");
            static readonly Regex explicitQuestion=Pattern(@"^(?:问题|题目|题干|提问|提示语|界面|场景|问|Q(?:uestion)?|screen|prompt|when)\s*[:：]\s*(?<body>.+)$");
            static readonly Regex questionEnd=Pattern(@"^(?<q>.+?[？?])\s*(?:[:：\-]\s*)?(?<answer>(?:[Aa答]\s*[:：]|"+Action+@").+)$");
            static readonly Regex contextPair=Pattern(@"^(?<q>"+Quoted+@"|[^|｜]+?)\s*(?:[|｜]|[,，;；]\s*(?="+Action+@")|\s+(?="+Action+@"\s*[:：])|(?:→|=>|->))\s*(?<answer>.+)$");
            static readonly Regex answer=Pattern(@"^(?:答|A)\s*[:：]\s*");
            static readonly Regex chapter=Pattern(@"^(?:第\s*[0-9一二三四五六七八九十百零]+\s*[章幕节天卷话回部]|(?:chapter|episode|part|act|walkthrough|guide)\b|序章|尾声|结语|攻略说明|图例|目录|注意事项|(?:快速|主线|推荐|最佳|通关|完整)?(?:路线|攻略|流程|选项列表|操作步骤)\s*[:：]?$|.*(?:攻略|攻略详解|路线图|流程图|攻略指南|[Ww]alkthrough)$)");
            static readonly Regex bullet=Pattern(@"^(?:[-+*•●○▪◆]\s+|\d{1,4}[.)、．）:：]\s*|\d{1,3}\s+|[（(]\d{1,3}[)）]\s*|(?:步骤|step)\s*\d{1,3}[:：.、)]?\s*|[一二三四五六七八九十][、.]\s*|[①-⑳]\s*)");
            static readonly Regex letter=Pattern(@"^(?<letter>[A-H])[.．、)）:：]\s*(?<body>.+)$");
            static readonly Regex prefixMark=Pattern(@"^"+Mark+@"\s*[:：\-]?\s*");
            static readonly Regex suffixMark=Pattern(@"\s*"+Mark+@"(?:\s*[:：\-]?\s*[+＋]\d+.*)?$");
            static readonly Regex ordinaryNote=Pattern(@"^(?:[+＋−-]\s*\d|(?:结果|获得|说明|备注|原因|提示|注意|奖励|惩罚|如果|若是|否则|条件|前置|跳转|建议先存档|存档点|此处|后果|成就|分支|可选|任意|随意|任选|二选一|多选|choice[s]|note|tip|optional|warning|if|else|result|reward|save\s+(?:here|first)|chapter)\s*(?:[:：]|\s|$)|(?:如果|否则|前置要求|跳转至)|【(?:可选|警告|错误|失败|提示|结果)】|\[(?:optional|warning|wrong| )\]|[|｜]|(?:https?|file):|[<>$]|[/\\]{2}|[=\-_*]{3}|第\s*\d+\s*页|page\s+\d+|\d+$)");
            static readonly Regex multi=Pattern(@"(?:\s+(?:/|or)\s+|或者|任选|任意选|均可|随意|二选一|都可|都行|或选|另一条路线|[，,]或|五选一|多选|均不影响)");
            static readonly Regex quoteOnly=Pattern("^"+Quoted+"$");
            static readonly Regex quotedInstruction=Pattern(@"(?<op>"+Choose+"|"+Click+"|"+Input+@")\s*[:：]?\s*(?<v>"+Quoted+@")");
            static readonly Regex index=Pattern(@"^(?:第\s*|#\s*|选项\s*|option\s*|no\.\s*)?(?<n>[1-9]\d{0,2}|[一二三四五六七八九十])\s*(?:个(?:选项)?|项|号(?:选项)?)?$");
            static readonly Regex count=Pattern(@"^(?<value>.+?)\s*(?:[x×*]\s*(?<n>[0-9]{1,3})|(?<n>[0-9]{1,3})\s*(?:次|times))$");
            static readonly Regex gain=Pattern(@"\s+(?:[+\-＋−]\s*\d+(?:\s*(?:点|好感|好感度|points?))?|[（(]\s*[+＋\-]\d+\s*[）)])$");
            static readonly Regex tableBorder=Pattern(@"^[:：\-\s|｜]+$");
            static readonly Regex embeddedChoices=Pattern(@"^\d+(?:\.\d+){1,4}\s*(?:选择|问题|题目|结果|前置|条件|分支|选择题|choice|question)\s*[:：]");
            static readonly Regex quickRow=Pattern(@"^(?<n>\d{1,3}|操作\s*[A-Z])\s+(?<topic>\S+)\s+(?<step>.+?)\s+\d{1,4}$");
            static readonly Regex longToken=Pattern(@"(?:\s*→\s*|\s*⇒\s*|\s*➜\s*|\s*->\s*|\s*=>\s*|\s+>\s+)");
            static readonly Regex nextAction=Pattern(@"(?:[；;]|(?:[，,、]\s*(?:"+Sequence+@"\s*)?|(?:然后|接着|再|之后|then\b)\s*)(?="+Action+@"))");
            static readonly Regex commandOrder=Pattern(@"(?:依次|分别|按顺序|按以下顺序|逐个|in\s+order)");
            static readonly Regex cue=Pattern("^(?:当|在).{0,20}?(?:说出|说到|喊出|说|出现|显示)\\s*(?<cue>"+Quoted+")\\s*时[，, ]*(?:立即|马上)?(?:攻击|出手|反击|点击(?:唯一)?按钮)[。！!]?$");
            static readonly Regex sequenceSplit=Pattern(@"(?:\s*[、,，]\s*|\s+then\s+|(?<=\d)[\-－](?=\d))");
            static readonly Regex blocked=Pattern(@"(?:^#\s|^\s*[=<>]|://|javascript\s*:|(?:^|\s)(?:powershell|cmd\.exe|python(?:3)?|curl|start-process|exec|eval|import|__import__|os\.system)(?:\s|\()|(?:[A-Z]:\\)|(?:解压|压缩包|网盘|帐号|账号|登录|激活|兑换|验证码|银行卡|支付|会员|购买|许可|patreon|license|payment|password)\s*(?:码|密码|code|key|[:：=]))");

            // Bound the number of messages on large reference documents.
            void Warn(int line,string reason)
            {
                if (notes.Count<14) notes.Add("第 "+line+" 行，"+reason);
                else skipped++;
            }
            static string Clean(string s) => s.Trim().Replace("**","").Trim(' ','\t','\uFEFF');
            static string Unquote(string s)
            {
                s=s.Trim();
                if (!quoteOnly.IsMatch(s)) return s;
                string v=s.Substring(1,s.Length-2);
                return s[0]=='"' ? v.Replace("\"\"","\"") : v;
            }
            static string Kind(string op) => input.IsMatch(op) ? "input" : click.IsMatch(op) ? "click" :
                key.IsMatch(op) ? "key" : manual.IsMatch(op) ? "manual" : "choice";
            static string KeyName(string s)
            {
                switch (s.ToLowerInvariant().Trim().TrimEnd('键').Trim())
                {
                    case "space": case "spacebar": case "空格": return "space";
                    case "return": case "enter": case "回车": return "enter";
                    case "left": case "左": case "←": case "向左": return "left";
                    case "right": case "右": case "→": case "向右": return "right";
                    case "up": case "上": case "↑": case "向上": return "up";
                    case "down": case "下": case "↓": case "向下": return "down";
                    default: return "";
                }
            }
            void Add(int line,string kind,string value,string context,bool explicitAction)
            {
                value=value.Trim();
                bool literal=quoteOnly.IsMatch(value);
                int repeat=1;
                if (!literal && (kind=="click" || kind=="key"))
                {
                    var times=count.Match(value);
                    if (times.Success)
                    {
                        repeat=int.Parse(times.Groups["n"].Value);
                        if (repeat<1 || repeat>32) { Warn(line,"重复次数需在 1 至 32 之间。");return; }
                        value=times.Groups["value"].Value.Trim();
                        literal=quoteOnly.IsMatch(value);
                    }
                }
                if (!literal && kind!="manual" && multi.IsMatch(value))
                {
                    Warn(line,"有多个候选项，请在攻略里保留一项。");
                    return;
                }
                if (!literal && (kind=="choice" || kind=="click")) value=gain.Replace(value,"").Trim();
                if (literal) value=Unquote(value);
                if (kind=="key")
                {
                    value=KeyName(value);
                    if (value==""){ Warn(line,"按键无法识别，请改为手动操作。");return; }
                }
                if (kind=="manual" && value=="") value="请在游戏中完成当前互动";
                if (string.IsNullOrWhiteSpace(value) || value.Length>240 || context.Length>240 ||
                    blocked.IsMatch(value) || value.Any(char.IsControl) || context.Any(char.IsControl) ||
                    !literal && (value.Contains("「")!=value.Contains("」") || value.Contains("“")!=value.Contains("”")))
                {
                    Warn(line,"内容为空、过长或包含非游戏操作，已跳过。");
                    return;
                }
                int number=0;
                if (!literal && explicitAction && kind=="choice")
                {
                    var pos=index.Match(value);
                    if(pos.Success)
                    {
                        string raw=pos.Groups["n"].Value;
                        if (!int.TryParse(raw,out number)) number="一二三四五六七八九十".IndexOf(raw,StringComparison.Ordinal)+1;
                        if (number>250) {Warn(line,"选项序号过大，数字答案请用引号括起。");return;}
                    }
                }
                if (steps.Count+repeat>StepLimit) throw new InvalidDataException("识别超过 5000 步，请按章节分开导入。");
                for (int n=0;n<repeat;n++) steps.Add(new GuideStep(kind,value,context,line,number));
            }

            // Split delimiters only outside quotation marks. Quoted menu text
            // can contain arrows, commas, another verb, or a literal key name.
            static IEnumerable<string> Split(string text,Regex delimiter)
            {
                int start=0;
                var ranges=quotedSpan.Matches(text);
                int r=0;
                foreach(Match m in delimiter.Matches(text))
                {
                    while(r<ranges.Count && m.Index>=ranges[r].Index+ranges[r].Length)r++;
                    if (r<ranges.Count && m.Index>=ranges[r].Index) continue;
                    yield return text.Substring(start,m.Index-start).Trim();
                    start=m.Index+m.Length;
                }
                yield return text.Substring(start).Trim();
            }
            static readonly Regex quotedSpan=Pattern(Quoted);
            static readonly Regex chainText=Pattern(@"^(?:连点|连续点击)\s*(?<value>"+Quoted+@")\s*(?<n>[0-9]{1,2})\s*次$");
            static readonly Regex softSelect=Pattern(@"^(?:先存档[，,]\s*|(?:直接|这里|此处|建议|推荐|请)\s*[:：]?\s*)(?="+Action+@")");
            static readonly Regex inputSequence=Pattern(@"^\d{1,4}(?:\s*[、，,]\s*\d{1,4})+$");
            static readonly Regex prose=Pattern(@"(?:[，。！？!?].{6,}|^.{50,}|(?:然后|虽然|之前|以后|之后|下一个|就可以|会有|可以|接下来|即可|注意事项|如果|(?:攻略|剧情|步骤)说明|请自行|选择题|好感度|需要|最多|自动获得|[?？]$|然后选择|这个选项|这条路线|对话框|进入下一|不会影响|按任意键|直接跳过|建议存档|try again|you can|you should|you will|optional|otherwise))");
            static bool Caption(string value) => value.Length<=80 && !ordinaryNote.IsMatch(value) &&
                !chapter.IsMatch(value) && !prose.IsMatch(value) && !blocked.IsMatch(value) && !multi.IsMatch(value);
            void Actions(int line,string row,string context="",string inherited="",bool allowBare=false)
            {
                if (row.Length==0 || blocked.IsMatch(row)) return;
                var timed=cue.Match(row);
                if(timed.Success && context.Length==0)
                {
                    Add(line,"click","唯一按钮",Unquote(timed.Groups["cue"].Value),true);
                    return;
                }
                row=softSelect.Replace(row,"");
                if (answer.IsMatch(row)) row=answer.Replace(row,"输入：");
                if (inherited=="key" && KeyName(row)!=""){ Add(line,"key",row,context,true);return; }
                if (row.Length<=12 && keyArrow.IsMatch(row)){Add(line,"key","right",context,true);return;}
                bool chain=longToken.IsMatch(row) && !quoteOnly.IsMatch(row);
                string kind=inherited;
                bool ordinalChain=false;
                bool sequential=commandOrder.IsMatch(row);
                foreach(string segment in Split(row,longToken))
                foreach(string raw in Split(segment,nextAction))
                {
                    if (raw=="") continue;
                    if (kind=="key" && KeyName(raw)!=""){ Add(line,"key",raw,context,true); continue; }
                    var repeated=chainText.Match(raw);
                    if (repeated.Success)
                    {
                        Add(line,"click",repeated.Groups["value"].Value+" ×"+repeated.Groups["n"].Value,context,true);
                        kind="click";
                        continue;
                    }
                    var cmd=instruction.Match(raw);
                    string value=raw;
                    bool explicitAction=cmd.Success;
                    if (explicitAction)
                    {
                        string op=cmd.Groups["op"].Value;
                        kind=Kind(op);
                        ordinalChain=kind=="choice";
                        value=cmd.Groups["value"].Value.Trim();
                        if (inherited=="click" && (op=="按" || op=="按下") && KeyName(value)=="") kind="click";
                        if (!quoteOnly.IsMatch(value) && !sequential && prose.IsMatch(value.TrimEnd('？','?')))
                        {
                            var partial=quotedInstruction.Match(raw);
                            if (!partial.Success || multi.IsMatch(value)) { Warn(line,"长句或分支说明请拆成单步操作。");continue; }
                            value=partial.Groups["v"].Value;
                        }
                    }
                    else if (kind=="" && !chain && !allowBare && !quoteOnly.IsMatch(value)) continue;
                    if (kind=="") kind="choice";
                    if (sequential || (kind=="key" && (value.Contains(",") || value.Contains("，"))) ||
                        ((kind=="input" || kind=="click" || kind=="key") &&
                        (value.Contains("、") || inputSequence.IsMatch(value))))
                    {
                        foreach (var piece in Split(value,sequenceSplit))
                            Add(line,kind,piece,context,explicitAction);
                    }
                    else Add(line,kind,value,context,explicitAction || ordinalChain);
                }
            }
            static readonly Regex keyArrow=Pattern(@"^"+Key+@"\s*[:：]?\s*→$");

            sealed class Columns
            {
                internal int What=-1, Context=-1, Flag=-1, Width;
                internal string Kind="";
            }
            static readonly Regex tableDivider=Pattern(@"[|｜\t]");
            static readonly Regex tableFlag=Pattern(@"^(?:是|选|推荐|正确|最佳|true|yes|y|1|best|recommended|"+Mark+@")$");
            static Columns Header(string[] cells)
            {
                var c=new Columns{Width=cells.Length};
                int option=-1,ordinal=-1;
                for(int i=0;i<cells.Length;i++)
                {
                    switch(cells[i].Trim().ToLowerInvariant())
                    {
                        case "问题": case "题干": case "场景": case "界面": case "question":
                        case "prompt": case "screen": case "context": c.Context=i;break;
                        case "正确选项": case "推荐选择": case "推荐选项": case "建议选择":
                        case "pick": case "recommended choice": c.What=i;c.Kind="choice";break;
                        case "推荐": case "推荐答案": case "最佳": case "recommended": c.Flag=i; break;
                        case "是否推荐":case "正确":case "best":case "correct": c.Flag=i;break;
                        case "选项": case "选择": case "option":case "choice": option=i;break;
                        case "答案": case "输入":case "谜底":case "answer":case "input":
                            c.What=i;c.Kind="input";break;
                        case "点击":case "按钮":case "button":case "click":c.What=i;c.Kind="click";break;
                        case "步骤":case "step":ordinal=i;break;
                        case "操作":case "action":case "攻略": c.What=i;break;
                    }
                }
                if(c.What<0 && option>=0 && (c.Flag>=0 || c.Context>=0 || ordinal>=0)){ c.What=option;c.Kind="choice"; }
                if(c.What<0 && c.Flag>=0){ c.What=c.Flag;c.Flag=-1;c.Kind="choice"; }
                if(c.What<0 && ordinal>=0 && option<0){c.What=ordinal;}
                return c.What<0 ? null : c;
            }
            Columns columns;
            bool Table(int line,string row)
            {
                if (!tableDivider.IsMatch(row)){columns=null;return false;}
                if (tableBorder.IsMatch(row))return true;
                string[] cells=Split(row.Trim().Trim('|','｜'),tableDivider).Select(Clean).ToArray();
                if (cells.Length<2){columns=null;return false;}
                if (columns==null || columns.Width!=cells.Length)
                {
                    columns=Header(cells);
                    return columns!=null || row.StartsWith("|");
                }
                if (columns.Flag>=0 && !tableFlag.IsMatch(cells[columns.Flag]))return true;
                var content=cells[columns.What];
                if (content=="") return true;
                string context=columns.Context<0 ? "" : Unquote(cells[columns.Context]);
                if(columns.Kind!="" && !longToken.IsMatch(content) && content.IndexOfAny(new[]{':','：'})<0)
                    Add(line,columns.Kind,content,context,false);
                else Actions(line,content,context,columns.Kind,true);
                return true;
            }

            // A contents page with a short callout, route advice and a page
            // number is already the ordered route. Do not replay the entire
            // reference section with all alternatives afterwards.
            static readonly Regex quickTitle=Pattern(@"^(?:快速路线|速通路线|推荐路线|简明路线|quick route)$");
            bool Quick(string[] lines)
            {
                for(int i=0;i<Math.Min(lines.Length,250);i++)
                {
                    if (!quickTitle.IsMatch(lines[i])) continue;
                    int hits=0;
                    for(int j=i+1;j<Math.Min(lines.Length,i+18);j++)
                        if(quickRow.IsMatch(lines[j]))hits++;
                    if (hits<3) continue;
                    for(int j=i+1;j<lines.Length;j++)
                    {
                        string row=lines[j];
                        if (row=="" || row.Length>200) continue;
                        var m=quickRow.Match(row);
                        if(!m.Success)
                        {
                            if(row.Contains("核对表") || row.Contains("返回目录") || row.Contains("攻略 /"))break;
                            continue;
                        }
                        string val=m.Groups["step"].Value;
                        if(multi.IsMatch(val)){Warn(j+1,"快速路线有多个选项，请自行确认。");continue;}
                        bool operation=m.Groups["n"].Value.StartsWith("操作");
                        if(operation)
                        {
                            if(longToken.IsMatch(val))
                            {
                                int edge=val.IndexOf(' ');
                                if(edge>=0 && !val.Substring(edge).TrimStart().StartsWith("→") && val.Substring(0,edge).Length>1)
                                    val=val.Substring(edge+1);
                                Actions(j+1,val,"","click",true);
                            }
                            else Add(j+1,"manual",m.Groups["topic"].Value+" "+val,"",true);
                            continue;
                        }
                        var ins=quotedInstruction.Match(val);
                        if (ins.Success) val=ins.Groups["v"].Value;
                        if (Caption(val) || quoteOnly.IsMatch(val)) Add(j+1,"choice",val,"",false);
                    }
                    if (steps.Count!=0){Warn(i+1,"采用快速路线表，已略过后文的详细分支。");return true;}
                }
                return false;
            }

            // Numbered reference sheets often list every choice together
            // with its consequences. Never assume the first option is best.
            static readonly Regex sectionId=Pattern(@"^\d{1,3}(?:\.\d{1,3}){1,4}\s*(?:[-—]|$|[^\d.])");
            static readonly Regex noteTag=Pattern(@"^(?:【(?:推荐|正确|可选|警告|失败|错误)】|\[(?:recommended|correct|optional|warning|wrong)\])");
            static string Marked(string row,string previous)
            {
                if (!prefixMark.IsMatch(row) && !suffixMark.IsMatch(row))return null;
                string body=prefixMark.Replace(suffixMark.Replace(row,""),"").Trim();
                if (body=="" || (noteTag.IsMatch(row) && gainNote.IsMatch(body)))
                    return previous=="" ? null : previous;
                return body;
            }
            static readonly Regex gainNote=Pattern(@"^(?:[^，。！？]{0,10}\s*)?[+＋−-]\s*\d|^(?:确认后|唯一能|解锁|失败|成功)");
            static readonly Regex heading=Pattern(@"^(?:##*\s+|\*{3,}|-{3,}|(?:[A-Za-z0-9 ]+\s+)?/\s*\d+)");
            static readonly Regex tableTitle=Pattern(@"^(?:.*\s+)?(?:候选项|可选项|任选一项|可选答案|选项列表|可选项如下|可选回答|可选答案如下|选项|options?|choices?)\s*[:：]?$");
            static readonly Regex plainLine=Pattern(@"^(?:[A-Z][\w'’\- ]{0,60}|[\u3400-\u9fff\w…！。，？!?、,. '’\-]{1,66})$");
            static readonly Regex questionMark=Pattern(@"[?？]$");
            static readonly Regex optionList=Pattern(@"^\s*(?:\d{1,2}[.)、]|[A-H][.)、:：])");
            static readonly Regex answerChoice=Pattern(@"(?:答案|正确答案|answer|选|选择|推荐)\s*[:：]?\s*([A-H])\s*$");
            static readonly Regex lockAnswer=Pattern(@"^(?:打开|解开|开启)?(?:手提箱|保险箱|密码锁|密码箱|箱子|储物柜|门锁|safe\b|briefcase\b|lock\b)\s*[,，]?\s*(?:的?\s*(?:密码|组合|口令|code|combination))?\s*(?:是|为|is\b|[:：=])\s*[:：]?\s*(?<digits>[0-9]{1,12}(?:\s*[-－、,，]\s*[0-9]{1,4}){0,8})[。.]?$");
            static readonly Regex orderTitle=Pattern(@"^(?:正确的?|推荐的?)?(?:点击|按键|输入|按钮|选择|操作)?顺序(?:是|如下|为)?\s*[:：]$");
            static readonly Regex navigation=Pattern(@"(?:[‹›]|^至\s*\d|^选(?:择|项)?\s*(?:选后变化|结果|后变化|内容|效果)|^(?:点|点击)(?:下方|上方|下列|以上|以下).*(?:条目|页面|章节|链接)|^\d+(?:\s+\d+){2,}|^目录\s|^第?\d+\s*/\s*\d+)");
            static readonly Regex numberSpace=Pattern(@"^\d{1,3}\s+");
            static string WithoutBullet(string s) => bullet.Replace(s,"").Trim();

            // Resolve short answer keys (A, B, C...) inside this option list
            // only. Ambiguous or missing keys should leave the choice for the player.
            bool LetterBlock(string[] lines,ref int i,string context)
            {
                if (!letter.IsMatch(lines[i])) return false;
                var candidates=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                var recommended=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int j=i;
                for(;j<lines.Length;j++)
                {
                    var m=letter.Match(lines[j]);
                    if (!m.Success) break;
                    string id=m.Groups["letter"].Value, body=m.Groups["body"].Value.Trim();
                    if (candidates.ContainsKey(id)) break;
                    var best=Marked(body,"");
                    if(best!=null) recommended.Add(id);
                    candidates.Add(id,best ?? body);
                }
                if (candidates.Count<2) return false;
                var answerKey=j<lines.Length ? answerChoice.Match(lines[j]) : Match.Empty;
                if(answerKey.Success){ recommended.Add(answerKey.Groups[1].Value);j++; }
                if (recommended.Count==1 && candidates.TryGetValue(recommended.First(),out var caption))
                    Add(i+1,"choice",caption,context,false);
                else Warn(i+1,"列表没有唯一推荐项，已跳过。");
                i=j-1;
                return true;
            }

            bool Section(string[] lines,ref int i)
            {
                if(!embeddedChoices.IsMatch(lines[i]))return false;
                int j=i+1;
                string previous="",selected=null;
                int at=i;
                bool conflicting=false;
                for(;j<lines.Length && !sectionId.IsMatch(lines[j]) && !heading.IsMatch(lines[j]);j++)
                {
                    string row=WithoutBullet(lines[j]);
                    if (row=="") continue;
                    string marked=Marked(row,previous);
                    if (marked!=null)
                    {
                        if (selected!=null && selected!=marked) conflicting=true;
                        selected=marked;
                        at=j;
                    }
                    previous=Caption(row) ? row : "";
                }
                if(selected!=null && !conflicting) Add(at+1,"choice",selected,"",false);
                else Warn(i+1,"分支表没有唯一推荐项，已略过。");
                i=j-1;
                return true;
            }
            GuidePlan Finish()
            {
                if (skipped>0)notes.Add("另有 "+skipped+" 处需要核对。");
                if (steps.Count==0)notes.Add("未识别到明确步骤，请粘贴推荐路线，或每行写一条选择、输入、点击或手动操作。");
                return new GuidePlan(steps,notes);
            }

            internal GuidePlan Read(string text)
            {
                if (string.IsNullOrWhiteSpace(text)) return Finish();
                string[] lines=text.Replace("\r\n","\n").Replace('\r','\n').Replace('\f',' ').Split('\n');
                if (lines.Length>150000) throw new InvalidDataException("攻略行数过多，请按章节导入。");
                int countRows=0,plain=0;
                bool inCode=false,reference=false;
                for (int i=0;i<lines.Length;i++)
                {
                    string s=Clean(lines[i]);
                    if (s.StartsWith("~~~") || s.StartsWith(new string((char)96,3))) {inCode=!inCode;lines[i]="";continue;}
                    if (s.Length>4096){Warn(i+1,"单行超过 4096 字，已略过。");lines[i]="";continue;}
                    if (inCode || s=="" || heading.IsMatch(s)) {lines[i]="";continue;}
                    lines[i]=s;
                    if(chapter.IsMatch(s))continue;
                    countRows++;
                    if (plainLine.IsMatch(s) && Caption(s) || instruction.IsMatch(s) ||
                        bullet.IsMatch(s) || quoteOnly.IsMatch(s) || longToken.IsMatch(s)) plain++;
                    if(embeddedChoices.IsMatch(s) || noteTag.IsMatch(s) || tableTitle.IsMatch(s)) reference=true;
                }
                if(Quick(lines))return Finish();
                bool plainList=!reference && countRows>0 && countRows<=400 && plain==countRows;
                string pending="";
                bool alternatives=false;
                string ordered="";
                for (int i=0;i<lines.Length;i++)
                {
                    string raw=lines[i];
                    if (raw==""){columns=null;alternatives=false;pending="";ordered="";continue;}
                    int line=i+1;
                    if (blocked.IsMatch(raw)) { Warn(line,"忽略了外部命令或非游戏输入。");continue; }
                    if (Section(lines,ref i)) {pending="";alternatives=false;ordered="";continue;}
                    bool numbered=bullet.IsMatch(raw);
                    string row=WithoutBullet(raw);
                    if (row=="" || chapter.IsMatch(row)){pending="";alternatives=false;continue;}
                    if(orderTitle.IsMatch(row))
                    {
                        ordered=row.Contains("按键") ? "key" : row.Contains("输入") ? "input" :
                            row.Contains("选择") ? "choice" : "click";
                        continue;
                    }
                    if(ordered!="" && numbered)
                    {
                        if(row.StartsWith("最后",StringComparison.Ordinal)) row=row.Substring(2);
                        Actions(line,row,"",ordered,true);
                        continue;
                    }
                    ordered="";
                    if(navigation.IsMatch(row) || numberSpace.IsMatch(raw) && !plainList &&
                        (!instruction.IsMatch(row) || multi.IsMatch(row)))continue;
                    var code=lockAnswer.Match(row);
                    if(code.Success)
                    {
                        foreach(string digit in Split(code.Groups["digits"].Value,sequenceSplit))
                            Add(line,"input",digit,"",true);
                        continue;
                    }
                    var q=explicitQuestion.Match(row);
                    var q2=questionEnd.Match(row);
                    if (q.Success || (q2.Success && !quoteOnly.IsMatch(instruction.Match(row).Groups["value"].Value)))
                    {
                        string body=q.Success ? q.Groups["body"].Value : row;
                        var split=contextPair.Match(body);
                        if (!split.Success) split=questionEnd.Match(body);
                        if (split.Success)
                        {
                            var prompt=Unquote(split.Groups["q"].Value);
                            Actions(line,split.Groups["answer"].Value.Trim(),prompt,"",true);
                            pending="";alternatives=false;
                        }
                        else { pending=Unquote(body);alternatives=true; }
                        continue;
                    }
                    if (Table(line,raw)) continue;
                    if (LetterBlock(lines,ref i,pending)) {pending="";alternatives=false;continue;}
                    if (tableTitle.IsMatch(row)){alternatives=true;continue;}
                    string previous=i>0 ? WithoutBullet(lines[i-1]) : "";
                    string tagged=Marked(row,previous);
                    if (tagged!=null)
                    {
                        if (tagged==previous && steps.Count>0 && steps[steps.Count-1].Line==i)continue;
                        Actions(tagged==previous ? i : line,tagged,pending,"choice",true);
                        pending="";continue;
                    }
                    if (i+1<lines.Length && noteTag.IsMatch(lines[i+1]))continue;
                    if (ordinaryNote.IsMatch(row) || sectionId.IsMatch(raw)) continue;
                    bool clear=instruction.IsMatch(row) || answer.IsMatch(row) || cue.IsMatch(row);
                    if (!clear && (questionMark.IsMatch(row) && i+1<lines.Length && (optionList.IsMatch(lines[i+1]) || answer.IsMatch(lines[i+1]))))
                    { pending=row;alternatives=true;continue; }
                    if (!clear && !alternatives && !multi.IsMatch(row) && !longToken.IsMatch(row))
                    {
                        var quoted=quotedInstruction.Matches(row);
                        if(quoted.Count>0)
                        {
                            foreach(Match ins in quoted) Add(line,Kind(ins.Groups["op"].Value),ins.Groups["v"].Value,pending,true);
                            pending="";continue;
                        }
                    }
                    if (!clear && alternatives) continue;
                    bool allowBare=(plainList || numbered && !reference) && Caption(row);
                    if(!clear && !allowBare && !longToken.IsMatch(row) && !quoteOnly.IsMatch(row))continue;
                    Actions(line,row,pending,"",allowBare);
                    pending="";alternatives=false;
                }
                return Finish();
            }
        }
    }
}
