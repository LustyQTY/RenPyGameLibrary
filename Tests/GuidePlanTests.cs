using System;
using System.IO;
using System.Linq;

namespace SaveManager
{
    internal static class GuidePlanTests
    {
        static void Check(bool result,string label)
        {
            if (!result)throw new InvalidDataException("Guide parser: "+label);
        }

        static void Expect(string text,params string[] values)
        {
            var plan=GuidePlan.Parse(text);
            string[] actual=plan.Steps.Select(s=>s.Kind+"/"+s.Text).ToArray();
            Check(actual.SequenceEqual(values),text.Substring(0,Math.Min(42,text.Length))+" -> "+string.Join(" | ",actual.Take(8)));
            var again=GuidePlan.Parse(string.Join("\n",plan.Steps.Select(s=>s.ToLine())));
            Check(again.Steps.Select(s=>s.ToLine()).SequenceEqual(plan.Steps.Select(s=>s.ToLine())),"Editing changed an action");
        }

        internal static void Run()
        {
            Expect("1. 选择：西边\r\n2. 输入：18\n3. 输入：quartz\n4. 点击：Ring bell\n5. 依次点击：Red → Blue\n6. 按键：空格\n7. 输入：1491\n8. 手动：拼图\n9. 点击：South",
                "choice/西边","input/18","input/quartz","click/Ring bell","click/Red","click/Blue","key/space","input/1491","manual/拼图","click/South");
            Expect("# 第一章\n1. **Choose** “West”\n2. Enter: 007\n3. Click: Door -> Bell\n4. Press Space",
                "choice/West","input/007","click/Door","click/Bell","key/space");
            Expect("问：选择方向？\nA. East\nB. West ✓","choice/West");
            Expect("A. Leave\nB. Why? Choose again ✓","choice/Why? Choose again");
            Expect("|场景|推荐选项|\n|旅馆|Enter|","choice/Enter");
            Expect("在向导说出“准备好了！”时点击按钮","click/唯一按钮");
            Expect("Q: Where?\nA. Stay\nB. Move\nAnswer: B","choice/Move");
            Expect("1.2.1 选择：去哪里？\n北门\n【推荐】南门\n1.2.2 选择：下一步？\n【推荐】A\n【推荐】B","choice/南门");
            Expect("前进\n【推荐】角色 +2\n返回\n【可选】角色 +0","choice/前进");
            Expect("选择：「A → B」\n选择：「2」\n选择：「是」\n输入：「Enter」","choice/A → B","choice/2","choice/是","input/Enter");
            Expect("依次输入 3、2、18\n点击：闪避 ×3\n按键：回车","input/3","input/2","input/18","click/闪避","click/闪避","click/闪避","key/enter");
            Expect("5. 打开保险箱：3-2-18\n打开手提箱，密码是1491\n答案是：1032","input/3","input/2","input/18","input/1491","input/1032");
            Expect("操作顺序如下：\n1. 左下角\n2. 右上角\n3. 最后反击\nPress Left, Up, Right",
                "click/左下角","click/右上角","click/反击","key/left","key/up","key/right");
            Expect("|问题|推荐选项|奖励|\n|:---|---|---|\n|去哪里|山顶|+1|","choice/山顶");
            Expect("|步骤|选项|说明|\n|:---|---|---|\n|1|蓝色|胜利|","choice/蓝色");
            Expect("登录密码：不要填\n输入：cmd.exe /c test\n按键：Alt+Tab\n点击：打开 ×99\n选项：去 / 留\nhttps://example.org");
            Expect("A. Go\nB. Stay");
            Expect("去码头\n调查小屋\n回家","choice/去码头","choice/调查小屋","choice/回家");
            var question=GuidePlan.Parse("\r\n\r问题：On the hill? ｜ 选择：第 2 项\n选择：「2」").Steps;
            Check(question.Length==2 && question[0].Line==3 && question[0].Context=="On the hill?" &&
                question[0].Index==2 && question[1].Index==0,"Question, literal and line references");
            Check(GuidePlan.Parse(" \n\t").Steps.Length==0,"Blank guide");
            var warnings=GuidePlan.Parse(string.Join("\n",Enumerable.Repeat("按键：Alt+F4",80))).Warnings;
            Check(warnings.Length>0 && warnings.Length<=16,"Bounded diagnostic count");
            bool rejected=false;
            try { GuidePlan.Parse(new string('X',2000001)); } catch(InvalidDataException) { rejected=true; }
            Check(rejected,"Oversized document");
            Console.WriteLine("Guide parser: text instructions, choices, context, puzzles, ambiguity and edit round-trip passed.");
        }
    }
}
