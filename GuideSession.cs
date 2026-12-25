using System;
using System.Linq;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Collections.Generic;

namespace SaveManager
{
    // One cursor per run. A prompt can consume at most one instruction.
    // Never search ahead to make an unrelated option fit a later line.
    internal sealed class GuideSession
    {
        internal const string Skip="\u001eLIBRARY_GUIDE_SKIP";
        internal readonly GuidePlan Plan;
        int position;
        int expectedManual=-1;
        internal int Position {
            get => Volatile.Read(ref position);
            set {
                if(value<0 || value>Plan.Steps.Length) throw new ArgumentOutOfRangeException(nameof(value));
                Interlocked.Exchange(ref position,value);
            }
        }
        internal GuideSession(GuidePlan plan) { Plan=plan??throw new ArgumentNullException(nameof(plan)); }
        internal string Opened()
        {
            int i=Position;
            int expected=Interlocked.Exchange(ref expectedManual,-1);
            if(i<Plan.Steps.Length && Plan.Steps[i].Kind=="manual" &&
               (i==expected || Plan.Steps[i].Context.Length==0) &&
               Interlocked.CompareExchange(ref position,i+1,i)==i)
                return Plan.Steps[i].Text;
            return null;
        }
        static readonly Regex Formatting = new Regex(@"\{[^{}\r\n]{0,160}\}", RegexOptions.CultureInvariant);
        static readonly Regex Meta = new Regex(@"(?:\b(?:password|passcode|activation|checkout|patreon|license|account|login|captcha|quit game|exit game|main menu|delete save|payment|subscription|purchase|open url|sign in|register|discord|age verification)\b|口令|激活码|付费|登录|注册账号|验证码|年龄验证|返回主菜单|退出游戏|删除存档|打开网址|购买|订阅|赞助|https?://)", RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static string Clean(string s)
        {
            if(string.IsNullOrWhiteSpace(s)||s.Length>4096) return "";
            try { s=Formatting.Replace(s,"").Normalize(NormalizationForm.FormKC).ToLowerInvariant(); }
            catch(ArgumentException){return "";}
            var text=new StringBuilder();
            // Keep arithmetic signs and directional arrows distinct. Stripping
            // every punctuation mark would turn +1 and -1 into the same move.
            foreach(char c in s)
                if(!char.IsWhiteSpace(c) && "。！？，、….,!?“”\"‘’'「」『』：:·•".IndexOf(c)<0)
                    text.Append(c);
            return text.ToString();
        }
        static IEnumerable<string> Labels(RoutePrompt q,int i)
        {
            yield return q.options[i];
            if(q.aliases!=null && q.aliases.Length==q.options.Length && q.aliases[i]!=null)
                foreach(var name in q.aliases[i].Take(10)) yield return name;
        }
        static bool MatchesContext(RoutePrompt q,string ctx)
        {
            if(string.IsNullOrWhiteSpace(ctx))return true;
            string wanted=Clean(ctx);
            if(wanted.Length==0)return false;
            return new[]{q.question,q.surface}.Concat(q.questions??Array.Empty<string>()).Any(s=>{
                var line=Clean(s);
                return line==wanted || (wanted.Length>=3 && line.Contains(wanted));
            });
        }
        static string Match(GuideStep step,RoutePrompt q,out string why)
        {
            why=null;
            if(!MatchesContext(q,step.Context)){why="题干或界面与攻略不一致";return null;}
            if(step.Kind=="manual")return ManualSession.ManualAnswer;
            var word=step.Text??"";
            if(q.kind=="puzzle" || q.kind=="text")
            {
                if(step.Kind!="input"){why="游戏正在等待输入";return null;}
                if(q.kind=="text" && step.Context.Length==0 && word.All(char.IsDigit))
                {why="正在询问姓名，请核对数字是否属于后面的谜题";return null;}
                if(word.Length==0||word.Length>128||word.Length>q.limit && q.limit>0 ||
                   word.Any(c=>char.IsControl(c)||char.IsSurrogate(c)||"[]{}".Contains(c)||
                       (q.allow!=null && !q.allow.Contains(c))||(q.exclude!=null && q.exclude.Contains(c)))||
                   Meta.IsMatch(word))
                {why="攻略答案不符合输入规则";return null;}
                return word;
            }
            if(q.kind=="play" && step.Kind=="key")
            {
                if((q.bindings??Array.Empty<string>()).Contains(word) &&
                   new[]{"space","enter","left","right","up","down"}.Contains(word)) return "key:"+word;
                why="当前界面没有对应按键";return null;
            }
            if(q.kind=="play" && step.Kind=="input" && q.dials>0)
            {
                if(word.Length==q.dials && word.Length<=12 && word.All(c=>c>='0'&&c<='9'))return "dial:"+word;
                why="攻略答案与转盘位数不一致";return null;
            }
            if(step.Kind!="choice" && step.Kind!="click")
            {why="当前操作与攻略步骤不一致";return null;}
            int match=-1;
            if(step.Index>0)
            {
                // Only use explicit ordinal instructions on a complete list.
                if(step.Index>q.options.Length || q.partial)
                {why="无法确认选项序号";return null;}
                match=step.Index-1;
            }
            else
            {
                var desired=Clean(word);
                if(desired.Length==0){why="缺少可匹配的文字";return null;}
                for(int i=0;i<q.options.Length;i++)
                {
                    if(!Labels(q,i).Any(v=>Clean(v)==desired)) continue;
                    if(match!=-1){why="有多个同名选项";return null;}
                    match=i;
                }
            }
            if(match<0){why="当前没有匹配的选项";return null;}
            if(Labels(q,match).Any(s=>Meta.IsMatch(s??""))){why="该操作需要你确认";return null;}
            return match.ToString(CultureInfo.InvariantCulture);
        }
        internal string Resolve(RoutePrompt q, Func<RoutePrompt,string> ask, Action<string> progress,CancellationToken token)
        {
            while(true)
            {
                token.ThrowIfCancellationRequested();
                int i=Position;
                var step=i<Plan.Steps.Length ? Plan.Steps[i] : null;
                string why="攻略已用完";
                if(q.kind=="cue" && step?.Kind!="manual")
                {
                    // Find one exact line in a short-lived dialogue overlay.
                    // Consume only when the button at that line is verified.
                    var target=Clean(step?.Context);
                    if(step?.Kind=="click" && target.Length>0)
                    {
                        var matches=Enumerable.Range(0,q.options.Length)
                            .Where(n=>Labels(q,n).Any(v=>Clean(v)==target)).Take(2).ToArray();
                        if(matches.Length==1)return matches[0].ToString(CultureInfo.InvariantCulture);
                    }
                    q.GuideHint="对白中有临时按钮，未能唯一确定操作时机，请在游戏里操作。";
                    return ManualSession.ManualAnswer;
                }
                string answer=step==null ? null : Match(step,q,out why);
                if(answer!=null)
                {
                    if(answer!=ManualSession.ManualAnswer && Interlocked.CompareExchange(ref position,i+1,i)!=i)continue;
                    q.Guided=answer!=ManualSession.ManualAnswer;
                    if(!q.Guided)expectedManual=i;
                    q.GuideHint=q.Guided ? "" : "攻略指定由你操作这一步。";
                    if(q.Guided) progress($"按攻略完成 {i+1} / {Plan.Steps.Length} 步   ·   第 {step.Line} 行");
                    return answer;
                }
                if(q.kind=="menu" && q.options.Length==1 && !Labels(q,0).Any(s=>Meta.IsMatch(s??"")) &&
                   step?.Kind!="manual" && step?.Index is not > 0)
                {
                    // As in ordinary mode, a single unambiguous continuation
                    // is not a branch. It never consumes an unmatched step.
                    q.Guided=true;
                    return "0";
                }
                q.GuideSkip=step!=null;
                q.GuideHint=step==null ? "攻略已用完，请自行完成后续操作。" :
                    $"{why}。攻略第 {i+1} 步（原文第 {step.Line} 行）  {step.Summary}";
                if(q.kind=="play" && q.options.Length>0 && step!=null && q.GuideHint.Length<150)
                    q.GuideHint+="\n当前按钮　"+string.Join("、",q.options.Take(6));
                if(q.kind=="play"||q.kind=="puzzle"||q.kind=="cue")return ManualSession.ManualAnswer;
                var input=ask(q);
                if(input!=Skip || step==null)return input;
                Interlocked.CompareExchange(ref position,i+1,i);
            }
        }
    }
}
