using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SaveManager
{
    // A Ren'Py save ID identifies a storage group, not necessarily a single game.
    // Split the sidebar only. Shared shelves and activity checks keep their original ID.
    public static class SeasonViews
    {
        static readonly Regex Marker = new Regex(
            @"(?:(?<![a-z0-9])s|season[ _.-]*)(?<n>[0-9]{1,2})(?=$|[ _.-]|e[0-9])|第\s*(?<n>[0-9]{1,2}|[一二三四五六七八九十])\s*季",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static (int Number,string Stem) Identify(Shelf shelf)
        {
            string Stem(string name) => Regex.Replace(name,@"[^\p{L}\p{Nd}]","").ToLowerInvariant();
            var loc = shelf.Where;
            foreach (var source in new[]{shelf.Title}.Concat(loc.Launchers.Select(Path.GetFileNameWithoutExtension))
                .Concat(new[]{Path.GetFileName(loc.GameRoot)}))
            {
                if (string.IsNullOrEmpty(source)) continue;
                var hit = Marker.Match(source);
                if (!hit.Success) continue;
                string text = hit.Groups["n"].Value;
                if (!int.TryParse(text,out int number)) number = "一二三四五六七八九十".IndexOf(text,StringComparison.Ordinal)+1;
                if (number > 0) return (number, Stem(source.Substring(0,hit.Index)));
            }
            return (0, Stem(shelf.Title));
        }

        internal static string Label(int n) => n > 0 && n <= 10 ? "第" + "一二三四五六七八九十"[n-1] + "季" : $"第{n}季";

        public static List<Game> Expand(IEnumerable<Game> groups)
        {
            var output = new List<Game>();
            foreach (var group in groups)
            {
                var installs = group.Shelves.Where(s => s.Where.GameRoot != null).ToList();
                if (installs.Count < 2) { output.Add(group); continue; }
                var parts = installs.ToDictionary(s => s,Identify);
                // The original installment is sometimes named simply "Title", then "Title Season 2".
                // Don't treat an arbitrary version number, chapter, or ambiguous title as a season.
                var stems = new HashSet<string>(parts.Values.Where(v => v.Number > 1 && v.Stem.Length > 0)
                    .Select(v => v.Stem), Library.IgnoreCase);
                var seasons = installs.GroupBy(s => parts[s].Number == 0 && stems.Contains(parts[s].Stem)
                    ? 1 : parts[s].Number).OrderBy(g => g.Key).ToList();
                if (seasons.Count < 2 || seasons[0].Key == 0) { output.Add(group); continue; }

                var shared = group.Shelves.Where(s => s.Where.GameRoot == null).ToList();
                foreach (var season in seasons)
                {
                    var local = season.ToList();
                    string title = Library.IgnoreCase.Equals(group.Key, StrayProfile.Id) ? "流浪梦魇" :
                        Marker.Replace(local[0].Title,"").Trim(' ','-','_','.');
                    if (string.IsNullOrWhiteSpace(title)) title = group.Name;
                    output.Add(new Game {
                        Key = group.Key, Season = season.Key, SeriesTitle = Library.Pretty(title),
                        Name = Library.Pretty(title) + " · " + Label(season.Key),
                        Shelves = local.Concat(shared).ToList(), Last = local.Max(s => s.Latest?.Time ?? DateTime.MinValue),
                        Count = local[0].Files.Count
                    });
                }
            }
            return output;
        }

        internal static Game Restore(List<Game> games, string selected, Preferences prefs)
        {
            if (string.IsNullOrEmpty(selected)) return null;
            var exact = games.FirstOrDefault(g => Library.IgnoreCase.Equals(g.PreferenceKey,selected));
            if (exact != null) return exact;
            // A 2.3 selection, or a new scan that added/removed a season.
            string storage = selected.Split('|')[0];
            var rows = games.Where(g => Library.IgnoreCase.Equals(g.Key,storage)).ToList();
            // Startup can temporarily show the unsplit save group while the disk scan is running.
            var preferred = rows.FirstOrDefault(g => Library.IgnoreCase.Equals(g.PreferenceKey,prefs.Selected));
            if (preferred != null) return preferred;
            if (prefs.Launchers.TryGetValue(storage,out string saved))
            {
                var match = rows.FirstOrDefault(g => g.Shelves.Any(s => s.Where.Launchers.Contains(saved,Library.IgnoreCase)));
                if (match != null) return match;
            }
            if (prefs.Pairs.TryGetValue(storage,out var pair) && pair != null)
            {
                var match = rows.FirstOrDefault(g => g.Shelves.Any(s => s.Where.GameRoot != null && pair.Contains(s.Path,Library.IgnoreCase)));
                if (match != null) return match;
            }
            return rows.FirstOrDefault();
        }
    }
}
