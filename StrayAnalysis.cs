using System;
using System.Collections.Generic;
using System.IO;

namespace SaveManager
{
    // This profile only supports the two known scripts. Never execute script expressions.
    internal static class StrayAnalysis
    {
        internal static void Validate(string gameFolder, Dictionary<string,int[]> choices)
        {
            if (choices == null || choices.Count != 33)
                throw new InvalidDataException("路线所需的 33 项选择不完整。");
            Check(gameFolder, choices, "script.rpy", new[] {
                260,273,279,286,295,302,309,316,323,330,334,343,350,
                750,911,1713,1885,2434,2552,3422,3486
            });
            Check(gameFolder, choices, "chapter_2.rpy", new[] {
                912,1314,1818,2339,3271,3325,3339,3937,4308,4828,6040,6280
            });
        }

        static void Check(string folder, Dictionary<string,int[]> choices, string file, int[] menus)
        {
            var lines = File.ReadAllLines(Path.Combine(folder,file));
            void Expect(int number, string code)
            {
                if (number > lines.Length || lines[number-1].Split('#')[0].Trim() != code)
                    throw new InvalidDataException("路线条件或收益已变化，请检查 " + file + ":" + number);
            }

            foreach (int number in menus)
            {
                Expect(number,"menu:");
                string key = file + ":" + number;
                int indent = lines[number-1].IndexOf('m'), depth = -1, count = 0;
                // Indentation varies in Chapter 2. Count only direct children, skipping nested menus.
                for (int i = number; i < lines.Length; i++)
                {
                    string text = lines[i].TrimStart();
                    if (text.Length == 0 || text[0] == '#') continue;
                    int level = lines[i].Length - text.Length;
                    if (level <= indent) break;
                    if (depth < 0) depth = level;
                    if (level == depth && text[0] == '"' && text.TrimEnd().EndsWith("\":",StringComparison.Ordinal))
                        count++;
                }
                if (!choices.TryGetValue(key,out var pick) || pick == null || pick.Length != 2 ||
                    count != (number == 750 ? 3 : 2) || pick[1] != count || pick[0] < 1 || pick[0] > count)
                    throw new InvalidDataException("菜单选项与路线不匹配，请检查 " + key);
            }

            if (file == "script.rpy")
            {
                Expect(290,"$ against_athena = 11");
                Expect(293,"$ against_athena = 9");
                Expect(312,"$ invited_misty = 1");
                Expect(884,"if s_lst >= 10 and gbrla_lst >= 7:");
                Expect(1701,"if stfny_lst >= 3:");
                Expect(1883,"if cndy_lst < 17:");
                Expect(2363,"if tr_lst >= 18 and cndy_lst >= 17:");
                Expect(2480,"if tmra_lst >= 7:");
                Expect(3365,"if invited_misty >= 1 and misty_lst >= 8:");
                Expect(4634,"jump season2_chapter_2");
                return;
            }

            Expect(1,"label season2_chapter_2:");
            Expect(2,"$ chapter = 14");
            Expect(718,"if cndy_lst >= 18 and tr_lst >= 20 and cnt_lst >= 2:");
            Expect(1793,"if cndy_hrny_cntr_ch14 >= 90:");
            Expect(1794,"$ edged_cndy = 1");
            Expect(1814,"if cnt_helping_edge_cndy == 0:");
            Expect(1951,"if edged_cndy == 1:");
            // Menu 2339 distributes four points across two characters or concentrates them on one.
            Expect(2387,"$ tr_lst += 2");
            Expect(2388,"$ cnt_lst += 2");
            Expect(2524,"$ cnt_lst += 4");
            Expect(4310,"$ vns_kinky += 1");
            Expect(4361,"$ vns_kinky -= 1");
            Expect(7235,"if against_athena <= 9:");
            Expect(7241,"$ against_athena -= 1");
            Expect(7282,"$ against_athena -= 2");
            Expect(7313,"$ against_athena += 3");
            Expect(7933,"show screen tbc_in_s2 with Dissolve(1)");
        }
    }
}
