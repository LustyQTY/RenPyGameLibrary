using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace SaveManager
{
    internal sealed class RouteChoices
    {
        internal string Player = "", Ending;
        internal bool Spare = true, PriorFight, Focus, Bold;
        internal bool Generic, Each;
        internal int Chapter;
        internal Func<string[],int> PickChapter;
        internal GuidePlan Guide;
        internal GuideSession GuideCursor;
        internal Func<RoutePrompt,string> Ask;
        internal Action<ManualSession> Manual;
    }

    // A profile is tied to both the script and the native statement identifiers in its compiled files.
    internal static class StrayProfile
    {
        internal const string Id = "StrayIncubus-1661280563", Version = "Chapter_2a";
        internal const string Bootstrap = "StrayIncubusSeason2.py", Python = @"lib\py3-windows-x86_64\pythonw.exe";
        static readonly Dictionary<string,string> Required = new Dictionary<string,string> {
            [Bootstrap] = "5A2D8E648E3F4CBDCD32CBD2BB0BA48D10DE32FE14042E201A8BB7088CEFAD79",
            [Python] = "A650F7CB555D8D7407D2E26FE71B3AE42BE063E89468F32E8A3EC7AE5C68F7D3",
            [@"renpy\__init__.py"] = "65FB4E059EE9F089225F062462E1017B18161DE049CDE61166157D20CE6EFC30",
            [@"game\script.rpy"] = "A990D63422E2E0702E8F23B315891FFE444052E4ED3A0FAEED06BFEF1A939B18",
            [@"game\script.rpyc"] = "F6C7A62D0CE5B24C30E47DB884F08CEFC3BD0F1306023D0E1C67F648DFD0DBD6",
            [@"game\chapter_2.rpy"] = "939A90BC27A81E229508423804B8E716DD1AA80C46CEDF56EBD22D7514D4B1C7",
            [@"game\chapter_2.rpyc"] = "505D034BB3AC9FD3CED378887A001252CD0964ED4CF8139CFA73E18248C0B67B",
            [@"game\buttons.rpy"] = "75D77055DC6A23B6945CD7E4EEB68AD7863DE9D758A0C91FE642FAAE9E737AD9",
            [@"game\buttons.rpyc"] = "B73314344B72BC503C38F8E0B61778E4B6EBD9FA5A88D64856CA48EEF0A41FA0",
            [@"game\options.rpy"] = "F09C7A8514647576BA0199E1409CCBA4462C67B85A7ED27B8C700A6291B0EA3E"
        };

        internal static string CheckFiles(string root)
        {
            using var hash = SHA256.Create();
            foreach (var part in Required)
            {
                string path = Path.Combine(root,part.Key);
                if (!File.Exists(path)) return "这份游戏缺少 " + part.Key + "，请使用已适配的完整 Windows 版本。";
                using var file = File.OpenRead(path);
                if (BitConverter.ToString(hash.ComputeHash(file)).Replace("-","") != part.Value)
                    return "检测到不同的剧情脚本或运行环境（" + part.Key + "），已停止生成。";
            }
            return null;
        }

        internal static string Plan(string folder, RouteChoices route, string slot, out string title, out string label)
        {
            if (!Regex.IsMatch(slot ?? "",@"\A[1-9]\d{0,3}-[1-6]\z")) throw new ArgumentException("手动档位无效。");
            string player = (route.Player ?? "").Trim();
            if (player.Length > 20 || player.Any(c => char.IsControl(c) || "{}[]".Contains(c)))
                throw new ArgumentException("请检查主角姓名。");
            if (route.Chapter < 0 || route.Chapter > 2)
                throw new ArgumentException("该版本只有两章，请重新选择结束位置。");
            bool first = route.Chapter == 1;
            string ending = first ? null : route.Ending;
            string outcome = ending == "negotiate" ? "谈判" : ending == "leave" ? "撤离" : ending == "fight" ? "战斗" : null;
            if (!first && outcome == null) throw new ArgumentException("请先选择结尾分支。");
            if (ending == "negotiate" && route.PriorFight) throw new ArgumentException("第一季曾对抗雅典娜，无法谈判。");
            title = first ? "S2 · 第 1 章末" : "S2 · Chapter 2a · " + outcome;
            label = title + " · " + (player == "" ? "Zycris" : player) + " · " +
                (route.PriorFight ? "曾对抗" : "曾离开") + " / " + (route.Spare ? "放过" : "击杀");
            if (!first) label += " / " + (route.Focus ? "集中" : "均衡") + " / " + (route.Bold ? "强势" : "温和");

            var choices = new Dictionary<string,int[]>();
            void Menu(int line,int choice,int count = 2) => choices.Add("script.rpy:"+line,new[] {choice,count});
            void Next(int line,int choice) => choices.Add("chapter_2.rpy:"+line,new[] {choice,2});
            // First-season recap. Preserve the branches which open additional scenes and dialogue.
            Menu(260,2); Menu(273,1); Menu(279,1); Menu(286,route.PriorFight ? 1 : 2);
            Menu(295,1); Menu(302,1); Menu(309,1); Menu(316,route.Spare ? 2 : 1);
            Menu(323,1); Menu(330,1); Menu(334,1); Menu(343,2); Menu(350,1);
            // Chapter 1 and 2. Values are one-based indices into the actual enabled items.
            Menu(750,3,3); Menu(911,2); Menu(1713,1); Menu(1885,2);
            Menu(2434,1); Menu(2552,1); Menu(3422,1); Menu(3486,1);
            Next(912,2); Next(1314,2); Next(1818,1); Next(2339,route.Focus ? 2 : 1);
            Next(3271,2); Next(3325,1); Next(3339,1); Next(3937,2);
            Next(4308,route.Bold ? 1 : 2); Next(4828,1); Next(6040,1); Next(6280,2);

            StrayAnalysis.Validate(folder,choices);
            // Validate the whole pinned build, but only require choices reached before the selected stop.
            if (first) choices = choices.Where(p => p.Key.StartsWith("script.rpy:",StringComparison.Ordinal))
                .ToDictionary(p => p.Key,p => p.Value);
            // Read-only expectations. These are checked both before saving and after native reload.
            object stats = first ? new {
                chapter = 13, against_athena = route.PriorFight ? 11 : 9, killed_specter = route.Spare ? 0 : 1
            } : new {
                chapter = 14, against_athena = (route.PriorFight ? 11 : 9) + (ending == "fight" ? 3 : ending == "leave" ? -2 : -1),
                mercury_ch14_met = ending == "fight" ? -1 : 3, killed_specter = route.Spare ? 0 : 1,
                tr_lst = route.Focus ? 47 : 49, cndy_lst = 42, cnt_lst = route.Focus ? 18 : 16,
                edged_cndy = 1, vns_kinky = route.Bold ? 11 : 9, hly_lst = 24
            };
            return new JavaScriptSerializer().Serialize(new { choices, ending, player, slot, title, stats, first });
        }
    }
}
