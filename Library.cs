using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace SaveManager
{
    // Only the folders explicitly added by the user or found by the optional
    // disk scan are persisted. Every view and plan is rebuilt from live files.
    public sealed class Preferences
    {
        public List<string> Roots { get; set; } = new List<string>();
        public Dictionary<string, string[]> Pairs { get; set; } = new Dictionary<string, string[]>();
        public string Selected { get; set; }
        public bool Hotkey { get; set; }
        public bool SearchDrives { get; set; } = true;
        string theme = "System";
        public string Theme
        {
            get => theme;
            set => theme = value == "Light" || value == "Dark" ? value : "System";
        }
        public Dictionary<string,string> Launchers { get; set; } = new Dictionary<string,string>();
        public static Preferences Load(string file)
        {
            try
            {
                if (!File.Exists(file)) return new Preferences();
                var p = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(file));
                if (p?.Roots != null && p.Pairs != null)
                {
                    p.Launchers ??= new Dictionary<string,string>();
                    p.Roots = p.Roots.Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(Library.IgnoreCase).ToList();
                    return p;
                }
            }
            catch (Exception) { }
            return new Preferences { LoadFailed = true };
        }

        [ScriptIgnore] public bool LoadFailed;

        public void Save(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            if (LoadFailed && File.Exists(file))
                File.Copy(file,file + "." + Guid.NewGuid().ToString("N") + ".unreadable");
            LoadFailed = false;
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".new";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this));
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
    }

    public sealed class Shelf
    {
        public Location Where;
        public string Path => Where.Path;
        public string Title => Where.GameTitle ?? System.IO.Path.GetFileName(Path);
        public bool IsSnapshot;
        internal bool LocalOnly, CustomPath;
        public bool IsSync;
        public Shelf Mirror;
        public string Kind => IsSnapshot ? "只读副本" : IsSync ? "引擎 sync" : Where.IsAppData ? "系统目录" :
            Where.IsPortable ? "便携目录" : Where.GameRoot != null ? "游戏目录" : "自选目录";
        public string Version => !string.IsNullOrWhiteSpace(Where.Version) ? Where.Version : Latest?.GameVersion;
        public string Caption => Kind + (Where.IsAppData ? " · AppData" :
            string.IsNullOrWhiteSpace(Version) ? " · " + Title : " · " + Version.Replace('_', ' '));
        public Dictionary<string, SaveEntry> Files = new Dictionary<string, SaveEntry>(StringComparer.OrdinalIgnoreCase);
        public SaveEntry Latest => Files.Values.OrderByDescending(e => e.Time).FirstOrDefault();
        public string Key;
        public string Problem;
    }

    public sealed class Game
    {
        public string Key, Name;
        public int Season;
        public string PreferenceKey => Season == 0 ? Key : Key + "|season=" + Season;
        public string SeriesTitle;
        // At least one side must still refer to this season after a rescan or a manual comparison.
        internal bool Owns(Shelf s) => s != null && (Season == 0 ? Library.IgnoreCase.Equals(s.Key,Key) :
            Shelves.Any(row => row.Where.GameRoot != null &&
                (Library.IgnoreCase.Equals(row.Path,s.Path) || Library.IgnoreCase.Equals(row.Mirror?.Path,s.Path))));
        public List<Shelf> Shelves;
        public int Count, Differences;
        public DateTime Last;
        public Shelf First => Shelves[0];
        public Shelf Second => Season > 0 ? null : Shelves.Skip(1).FirstOrDefault();
    }

    public static class Library
    {
        public static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
        static string Canon(string s) => Regex.Replace(s ?? "", @"[^\p{L}\p{Nd}]", "").ToLowerInvariant();
        internal static string Pretty(string s)
        {
            s = Regex.Replace(s.Replace('_',' '), @"(?<=[a-z])(?=[A-Z])", " ");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        public static List<Game> Read(IEnumerable<Location> locations, string appRoot,
            CancellationToken token, Action<string> progress)
        {
            Shelf ReadOne(Location loc)
            {
                token.ThrowIfCancellationRequested();
                var s = new Shelf { Where = loc };
                if (!Directory.Exists(s.Path)) return s;
                try
                {
                    if ((File.GetAttributes(s.Path) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("目录为链接，已跳过。");
                    var files = Directory.EnumerateFiles(s.Path, "*.save")
                        .Where(p => IgnoreCase.Equals(Path.GetExtension(p), ".save"));
                    int i = 0;
                    foreach (string path in files)
                    {
                        token.ThrowIfCancellationRequested();
                        if (i++ % 20 == 0) progress?.Invoke("正在读取 " + s.Title + " · " + i);
                        s.Files[Path.GetFileName(path)] = SaveReader.Read(path);
                    }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    s.Problem = e.Message;
                }
                return s;
            }
            var shelves = locations.GroupBy(x => x.Path, IgnoreCase).Select(g => ReadOne(g.First())).ToList();

            var app = shelves.Where(s => s.Where.IsAppData).ToList();
            var byHash = app.SelectMany(s => s.Files.Values
                .Where(f => !string.IsNullOrEmpty(f.Hash) && string.IsNullOrEmpty(f.Error))
                .Select(f => new { f.Hash, Shelf = s })).ToLookup(t => t.Hash, t => t.Shelf);
            foreach (var s in shelves.ToArray())
            {
                var id = s.Where.SaveId;
                if (string.IsNullOrWhiteSpace(id) && !s.Where.IsAppData && s.Where.GameRoot != null)
                {
                    var matches = s.Files.Values.Where(f => !string.IsNullOrEmpty(f.Hash))
                        .SelectMany(f => byHash[f.Hash]).Distinct().ToList();
                    if (matches.Count == 1) id = matches[0].Where.SaveId;
                    else if (matches.Count == 0 && Canon(s.Title).Length >= 3)
                    {
                        // A unique name only suggests a comparison. It never authorizes a write.
                        var names = app.Where(a => Canon(a.Title) == Canon(s.Title)).ToList();
                        if (names.Count == 1) id = names[0].Where.SaveId;
                    }
                }
                s.Key = string.IsNullOrWhiteSpace(id) ? s.Path : id;
                // Ren'Py 8 also consults savedir/sync. Keep that physical copy
                // addressable without counting every identical slot twice.
                string mirror = Path.Combine(s.Path,"sync");
                if ((s.Where.IsAppData || s.Where.IsPortable || s.Where.GameRoot != null) &&
                    Directory.Exists(mirror) && !shelves.Any(x => IgnoreCase.Equals(x.Path,mirror)))
                {
                    s.Mirror = ReadOne(new Location { Path = mirror, GameTitle = s.Title,
                        SaveId = s.Where.SaveId, Version = s.Where.Version });
                    s.Mirror.Key = s.Key;
                    s.Mirror.IsSync = true;
                }
                if (s.Where.GameRoot != null && !string.IsNullOrWhiteSpace(s.Where.SaveId) &&
                    !shelves.Any(a => a.Where.IsPortable && IgnoreCase.Equals(a.Where.SaveId,id)) &&
                    SafeId(id) && Directory.Exists(appRoot) && !shelves.Any(a => a.Where.IsAppData &&
                    IgnoreCase.Equals(a.Where.SaveId, id)) && !Directory.Exists(Path.Combine(appRoot,id)))
                {
                    shelves.Add(new Shelf { Key = id, Where = new Location { IsAppData = true,
                        Path = Path.Combine(appRoot, id), SaveId = id, GameTitle = s.Title } });
                }
            }

            var games = new List<Game>();
            foreach (var group in shelves.GroupBy(s => s.Key, IgnoreCase))
            {
                var sorted = group.OrderByDescending(s => s.Where.IsAppData)
                    .ThenByDescending(s => s.Latest?.Time ?? DateTime.MinValue).ThenBy(s => s.Path).ToList();
                string title = (sorted.FirstOrDefault(s => s.Where.GameRoot != null) ?? sorted[0]).Title;
                games.Add(new Game { Key = group.Key, Name = Pretty(title), Shelves = sorted,
                    Count = sorted.SelectMany(s => s.Files.Keys).Distinct(IgnoreCase).Count(),
                    Differences = sorted.Count < 2 ? 0 : Compare(sorted[0],sorted[1]).Count(s => s.Different),
                    Last = sorted.Max(s => s.Latest?.Time ?? DateTime.MinValue) });
            }
            return games.OrderByDescending(g => g.Last).ThenBy(g => g.Name).ToList();
        }

        static bool SafeId(string id) => !string.IsNullOrWhiteSpace(id) &&
            id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && id == id.Trim().TrimEnd('.') &&
            !new[] { "sync","tokens","backups","persistent" }.Contains(id, IgnoreCase);

        public static List<Slot> Compare(Shelf a, Shelf b)
        {
            var keys = a.Files.Keys.Union(b?.Files.Keys.AsEnumerable() ?? Enumerable.Empty<string>(), IgnoreCase);
            var slots = keys.Select(key => {
                a.Files.TryGetValue(key, out var left);
                SaveEntry right = null;
                b?.Files.TryGetValue(key, out right);
                return new Slot { A = left, B = right, Name = key, Paired = b != null, Restore = a.IsSnapshot,
                    Incomplete = a.Problem != null || b?.Problem != null || b?.IsSnapshot == true };
            });
            return Ordered(slots).ToList();
        }

        // All lists share one type order. A time sort only affects the rows within each type.
        internal static IEnumerable<Slot> Ordered(IEnumerable<Slot> slots, SlotSort sort = SlotSort.Number)
        {
            var rows = slots.OrderBy(s => s.Kind);
            if (sort == SlotSort.Newest) rows = rows.ThenByDescending(s => s.Best.Time);
            if (sort == SlotSort.Oldest) rows = rows.ThenBy(s => s.Best.Time);
            return rows.ThenBy(s => s.Order,IgnoreCase).ThenBy(s => s.Name,IgnoreCase);
        }
    }

    public enum Mode { Missing, Newest, FromA, FromB }
    public enum Direction { Skip, ToB, ToA }
    public enum Status { Single, Equal, OnlyA, OnlyB, Conflict, Broken }
    internal enum SlotSort { Number, Newest, Oldest, Continuous }
    internal enum SlotKind { Manual, Auto, Quick, Exit, Other }

    public sealed class Slot
    {
        public SaveEntry A, B;
        public bool Paired, Restore, Incomplete;
        public string Name;
        public string Id => Regex.Replace(Path.GetFileNameWithoutExtension(Name), @"-LT\d+$", "", RegexOptions.IgnoreCase);
        // Prefix each digit run with its significant length, so 1-10 follows 1-9
        // even for numbers too long to parse as Int32. Windows filenames have at most 255 chars.
        public string Order => Regex.Replace(Id, @"[0-9]+", m => {
            string digits = m.Value.TrimStart('0');
            return digits.Length.ToString("D3",System.Globalization.CultureInfo.InvariantCulture) + digits;
        });
        internal static readonly string[] Categories = { "手动", "自动", "快速", "退出", "其他" };
        internal SlotKind Kind
        {
            get
            {
                string id = Id;
                if (Regex.IsMatch(id, @"^[0-9]+-[0-9]+$")) return SlotKind.Manual;
                if (id.StartsWith("auto-", StringComparison.OrdinalIgnoreCase)) return SlotKind.Auto;
                if (id.StartsWith("quick-", StringComparison.OrdinalIgnoreCase)) return SlotKind.Quick;
                return Library.IgnoreCase.Equals(id, "quit_save") ? SlotKind.Exit : SlotKind.Other;
            }
        }
        public string Category => Categories[(int)Kind];
        public string Title => Kind == SlotKind.Exit ? "退出存档" : Kind == SlotKind.Other ? Id :
            Category + "  " + Regex.Replace(Id, @"^(auto|quick)-", "", RegexOptions.IgnoreCase);
        public SaveEntry Best => B == null || A != null && A.Time >= B.Time ? A : B;
        public Status State => Bad(A) || Bad(B) ? Status.Broken : !Paired ? Status.Single :
            A == null ? Status.OnlyB : B == null ? Status.OnlyA :
            Library.IgnoreCase.Equals(A.Hash, B.Hash) ? Status.Equal : Status.Conflict;
        public bool Different => State != Status.Equal && State != Status.Single;
        static bool Bad(SaveEntry e) => e != null && (!string.IsNullOrEmpty(e.Error) || string.IsNullOrEmpty(e.Hash));
        public bool CanCopy => Paired && !Incomplete && State != Status.Equal && State != Status.Broken && (!Restore || A != null);
        public Direction Choose(Mode mode)
        {
            if (!CanCopy || (Restore && mode != Mode.FromA && mode != Mode.Missing)) return Direction.Skip;
            if (mode == Mode.FromA) return A == null ? Direction.Skip : Direction.ToB;
            if (mode == Mode.FromB) return B == null ? Direction.Skip : Direction.ToA;
            if (A == null) return Direction.ToA;
            if (B == null) return Direction.ToB;
            if (mode == Mode.Missing || A.HasEmbeddedTime != B.HasEmbeddedTime ||
                A.Time.Ticks / TimeSpan.TicksPerSecond == B.Time.Ticks / TimeSpan.TicksPerSecond) return Direction.Skip;
            return A.Time > B.Time ? Direction.ToB : Direction.ToA;
        }

        public CopyItem Plan(Direction d, Shelf a, Shelf b)
        {
            if (!CanCopy || (d != Direction.ToA && d != Direction.ToB) || a == null || b == null ||
                (d == Direction.ToA ? a.IsSnapshot || Restore : b.IsSnapshot) ||
                Library.IgnoreCase.Equals(a.Path,b.Path) || a.Problem != null || b.Problem != null)
                throw new InvalidOperationException("此槽位不可同步。");
            a.Files.TryGetValue(Name, out var currentA);
            b.Files.TryGetValue(Name, out var currentB);
            if (currentA != A || currentB != B || (d == Direction.ToB ? A : B) == null)
                throw new InvalidOperationException("对照目录或槽位已变化，请刷新后重新检查。");
            var source = d == Direction.ToB ? A : B;
            var target = d == Direction.ToB ? B : A;
            return new CopyItem { From = source.Path, SourceHash = source.Hash,
                To = target?.Path ?? Path.Combine(d == Direction.ToB ? b.Path : a.Path, Name),
                TargetHash = target?.Hash };
        }
    }
}

