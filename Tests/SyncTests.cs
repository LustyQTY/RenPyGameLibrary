using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace SaveManager
{
    static class SyncTests
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        static extern bool CreateSymbolicLink(string path, string target, int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetShortPathName(string path, StringBuilder result, int size);

        static void Assert(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }

        static string Refuse(Action action, string reason)
        {
            try { action(); }
            catch (IOException ex) { return ex.Message; }
            catch (UnauthorizedAccessException ex) { return ex.Message; }
            throw new Exception("应当拒绝：" + reason);
        }

        static string Hash(string path)
        {
            if (!File.Exists(path)) return null;
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        }

        static CopyItem Plan(string from, string dir)
        {
            var to = Path.Combine(dir, Path.GetFileName(from));
            return new CopyItem { From = from, To = to, SourceHash = Hash(from), TargetHash = Hash(to) };
        }

        static void EditTests(string tempRoot)
        {
            string root = Path.Combine(tempRoot, "槽位操作");
            string backup = Path.Combine(root, "Data", "Backups");
            string app = Directory.CreateDirectory(Path.Combine(root, "AppData", "游戏")).FullName;
            string saves = Directory.CreateDirectory(Path.Combine(root, "game", "saves")).FullName;
            string source = Path.Combine(app, "自定义 快速存档-LT12.save");
            string empty = Path.Combine(saves, "2-8-LT12.save");
            string old = Path.Combine(app, "10-9-LT12.save");
            File.WriteAllBytes(source, new byte[] { 0, 4, 21, 253, 239 });
            File.SetLastWriteTimeUtc(source, new DateTime(2017, 1, 3, 5, 0, 0, DateTimeKind.Utc));
            File.WriteAllText(old, "旧槽位");
            var stamp = File.GetLastWriteTimeUtc(source);
            var oldStamp = File.GetLastWriteTimeUtc(old);
            var engine = new SyncEngine(backup);
            CopyItem Copy(string from, string to) => new CopyItem {
                From = from, To = to, SourceHash = Hash(from), TargetHash = Hash(to)
            };
            CopyItem Delete(string path) => new CopyItem { To = path, TargetHash = Hash(path) };
            var add = Copy(source, empty);
            var overwrite = Copy(source, old);
            var remove = Delete(source);
            var move = new[] { add, overwrite, remove };
            void Original()
            {
                Assert(!File.Exists(empty) && Hash(source) == remove.TargetHash && Hash(old) == overwrite.TargetHash &&
                    File.GetLastWriteTimeUtc(source) == stamp && File.GetLastWriteTimeUtc(old) == oldStamp,
                    "保留或恢复原来的槽位和时间");
            }
            void Reject(params CopyItem[] bad)
            {
                Refuse(() => engine.EditSlots(bad, "不合规请求"), "禁止错误槽位操作");
                Original();
            }

            Refuse(() => engine.Apply(new[] { add }, ""), "普通同步禁止另存");
            Refuse(() => engine.Apply(new[] { remove }, ""), "普通同步禁止删除");
            Reject();
            Reject(new CopyItem { To = source });
            Reject(new CopyItem { To = source, TargetHash = Hash(source), SourceHash = Hash(source) });
            Reject(new CopyItem { To = source, TargetHash = Hash(old) });
            Reject(new CopyItem { From = source, To = empty });
            Reject(Copy(source, source));
            Reject(add, add);
            Reject(remove, remove);
            Reject(remove, add);
            Reject(overwrite, Delete(old));
            Reject(overwrite, Copy(old, empty));
            Reject(Copy(old, empty), overwrite);
            Reject(add, new CopyItem { To = source, TargetHash = Hash(old) });
            Reject(new CopyItem { To = Path.Combine(app, "..", "游戏", Path.GetFileName(source)), TargetHash = Hash(source) });
            foreach (var name in new[] { "0-4-LT12.save", "1-0-LT12.save", "01-8-LT12.save", "1-8-LT1.save",
                "1-2-LT012.save", "quick-8-LT12.save", "1-8-LT12.save.bak", "1-8.save", "1-１-LT12.save" })
                Reject(Copy(source, Path.Combine(saves, name)));
            var plain = Path.Combine(app, "custom.save");
            var persistent = Path.Combine(app, "persistent");
            File.WriteAllText(plain, "未带 LT 标识");
            File.WriteAllText(persistent, "不可修改");
            Reject(Copy(plain, empty));
            Reject(Delete(persistent));
            var protectedDir = Directory.CreateDirectory(Path.Combine(root, "Data", "Snapshots", "test", "A")).FullName;
            string protectedSave = Path.Combine(protectedDir, Path.GetFileName(old));
            File.Copy(old, protectedSave);
            Reject(Delete(protectedSave));
            Reject(Copy(source, protectedSave));
            Assert(!engine.History().Any(), "不合规请求不产生写入");

            File.WriteAllText(empty, "预览之后出现的新进度");
            Refuse(() => engine.EditSlots(move, ""), "新进度不能成为空槽位");
            Assert(File.ReadAllText(empty) == "预览之后出现的新进度", "不覆盖已有新进度");
            File.Move(empty, empty + ".later");
            var noSpace = new SyncEngine(backup, _ => 0);
            Refuse(() => noSpace.EditSlots(new[] { remove }, ""), "删除前也必须有足够的备份空间");
            Original();

            var deleted = engine.EditSlots(new[] { Delete(plain) }, "删除单个存档");
            string archive = Path.Combine(backup, deleted.Id, "0001.before.bak");
            Assert(!File.Exists(plain) && File.ReadAllText(archive) == "未带 LT 标识", "删除前保留原件");
            Refuse(() => noSpace.Undo(deleted.Id), "恢复删除文件需要可用空间");
            File.WriteAllText(archive, "损坏的备份");
            Refuse(() => engine.Undo(deleted.Id), "拒绝损坏的原件");
            Assert(!File.Exists(plain), "异常恢复未写入");
            File.WriteAllText(archive, "未带 LT 标识");
            engine.Undo(deleted.Id);
            Assert(File.ReadAllText(plain) == "未带 LT 标识", "可恢复删除的自定义文件");

            var copied = engine.EditSlots(new[] { add }, "另存");
            Assert(Hash(empty) == Hash(source) && File.GetLastWriteTimeUtc(empty) == stamp, "另存保留时间和来源");
            engine.Undo(copied.Id);
            Original();

            using (var hold = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                Refuse(() => engine.EditSlots(move, "删除中断"), "源被占用时停止移动");
            var pending = engine.History().Single();
            Assert(pending.Title.Contains("未完成") && Hash(source) == Hash(old) && Hash(source) == Hash(empty),
                "先写入全部副本再移除旧槽位");
            engine.Undo(pending.Id);
            Original();

            var moved = engine.EditSlots(move, "移动到两个位置");
            Assert(moved.Count == 3 && moved.Targets.Length == 2 && !File.Exists(source) &&
                Hash(old) == add.SourceHash && Hash(empty) == add.SourceHash, "一对多移动");
            var folder = Path.Combine(backup, moved.Id);
            Assert(Directory.GetFiles(folder, "*.before.bak").Length == 2 &&
                Directory.GetFiles(folder, "*.after.bak").Length == 2, "按操作保存所有版本");
            engine = new SyncEngine(backup);
            File.WriteAllText(source, "玩家在原位置创建的新进度");
            Refuse(() => engine.Undo(moved.Id), "删除后再建的存档不可覆盖");
            Assert(File.ReadAllText(source) == "玩家在原位置创建的新进度" && Hash(old) == add.SourceHash &&
                Hash(empty) == add.SourceHash, "发现新进度后整批不动");
            File.Move(source, source + ".later");
            using (var hold = File.Open(old, FileMode.Open, FileAccess.Read, FileShare.Read))
                Refuse(() => engine.Undo(moved.Id), "撤销移动过程中被占用");
            Assert(Hash(source) == add.SourceHash && Hash(empty) == add.SourceHash &&
                engine.History().Single().Title.Contains("未完成"), "撤销时先还原原件再移除副本");
            new SyncEngine(backup).Undo(moved.Id);
            Original();
            Assert(!engine.History().Any(), "中断后可完成撤销");

            // Match the two-location UI plan: one chosen copy, two destinations,
            // then remove both verified originals. A stale sibling blocks all writes.
            string left = Path.Combine(app, "auto-1-LT12.save");
            string right = Path.Combine(saves, "auto-1-LT12.save");
            File.Copy(source, left);
            File.Copy(source, right);
            var two = new[] { Copy(left, old), Copy(left, empty), Delete(left), Delete(right) };
            File.WriteAllText(right, "另一边的新进度");
            Refuse(() => engine.EditSlots(two, ""), "两处移动时另一份原件已变");
            Original();
            Assert(File.Exists(left) && File.ReadAllText(right) == "另一边的新进度", "不误删另一份原件");
            File.Copy(left, right, true);
            var both = engine.EditSlots(two, "移动两处相同进度");
            Assert(!File.Exists(left) && !File.Exists(right) && Hash(empty) == Hash(source) &&
                Hash(old) == Hash(source), "移动两处相同进度");
            engine.Undo(both.Id);
            Original();
            Assert(Hash(left) == Hash(source) && Hash(right) == Hash(source), "还原两处原件");
        }

        public static void Run(string tempRoot)
        {
            string game = Directory.CreateDirectory(Path.Combine(tempRoot, "版本 2", "game")).FullName;
            string saves = Path.Combine(game, "saves");
            string app = Directory.CreateDirectory(Path.Combine(tempRoot, "RenPy", "本地游戏-1")).FullName;
            string updated = Path.Combine(tempRoot, "RenPy", "本地游戏-2");
            string backups = Path.Combine(tempRoot, "历史");
            var engine = new SyncEngine(backups);
            string a = Path.Combine(app, "1-1-LT1.save"), b = Path.Combine(app, "auto-1-LT1.save");
            File.WriteAllText(a, "新版剧情");
            File.WriteAllText(b, "新增槽位");
            File.SetLastWriteTimeUtc(a, new DateTime(2016, 2, 2, 2, 2, 2, DateTimeKind.Utc));
            Assert(engine.History().Count == 0, "初始状态");
            var init = engine.Apply(new[] { Plan(a, saves), Plan(a, updated) }, "初次同步");
            Assert(Hash(Path.Combine(updated, Path.GetFileName(a))) == Hash(a), "可创建不同存档 ID");
            engine.Undo(init.Id);
            Assert(!Directory.GetFiles(updated).Any() && !Directory.GetFiles(saves).Any(), "撤销新目录里的存档");
            string c = Path.Combine(saves, Path.GetFileName(a));
            File.WriteAllText(c, "旧版剧情");
            string original = Hash(c);
            var before = File.GetLastWriteTimeUtc(c);
            var add = Plan(b, saves);
            var replace = Plan(a, saves);
            var mixed = new[] { add, replace };
            var record = engine.Apply(mixed, "双向 · 混合");
            Assert(Hash(c) == Hash(a) && Hash(add.To) == Hash(b), "文件内容");
            Assert(File.GetLastWriteTimeUtc(c) == File.GetLastWriteTimeUtc(a), "保留源时间");
            engine = new SyncEngine(backups);
            var item = engine.History().Single();
            Assert(item.Id == record.Id && item.Title == "双向 · 混合" && item.Count == 2, "持久备份");
            File.WriteAllText(c, "玩家新进度");
            var message = Refuse(() => engine.Undo(item.Id), "写入后又有进度");
            Assert(message.Contains(Path.Combine(backups, item.Id, "0002.before.bak")) &&
                message.Contains(Path.GetFileName(c)), "提示安全取回原始副本");
            Assert(File.ReadAllText(c) == "玩家新进度" && File.Exists(add.To), "整批撤销前预检");
            File.Copy(a, c, true);
            string oldCopy = Directory.GetFiles(Path.Combine(backups, item.Id), "*.before.bak").Single();
            string oldData = File.ReadAllText(oldCopy);
            File.WriteAllText(oldCopy, "已损坏");
            Refuse(() => engine.Undo(item.Id), "备份已损坏");
            File.WriteAllText(oldCopy, oldData);
            File.SetLastWriteTimeUtc(oldCopy, before);
            engine.Undo(item.Id);
            Assert(!File.Exists(add.To) && Hash(c) == original && File.GetLastWriteTimeUtc(c) == before, "撤销和时间");
            Assert(engine.History().Count == 0, "不重复撤销");
            Refuse(() => engine.Undo(item.Id), "重复撤销");
            Refuse(() => engine.Undo(@"..\bad"), "恶意编号");
            Refuse(() => engine.Apply(new[] { Plan(a, app) }, ""), "同文件");
            Refuse(() => engine.Apply(new[] { add, add }, ""), "重复目标");
            Refuse(() => engine.Apply(new[] { Plan(a, Path.Combine(saves, "..", "saves")) }, ""), "路径穿越");
            Refuse(() => engine.Apply(new[] { Plan(a, Path.Combine(tempRoot, "missing", "saves")) }, ""), "上级已移除");
            string other = Path.Combine(app, "persistent");
            File.WriteAllText(other, "设置和解锁");
            Refuse(() => engine.Apply(new[] { Plan(other, saves) }, ""), "禁止写入 persistent");
            var renamed = Plan(a, saves);
            renamed.To = add.To;
            Refuse(() => engine.Apply(new[] { renamed }, ""), "槽位改名");
            File.WriteAllText(c, "覆盖前已改变");
            Refuse(() => engine.Apply(mixed, ""), "旧计划目标内容过期");
            Assert(!File.Exists(add.To) && File.ReadAllText(c) == "覆盖前已改变", "整批写入前预检");
            File.WriteAllText(c, oldData);
            File.WriteAllText(b, "来源已改变");
            Refuse(() => engine.Apply(mixed, ""), "来源已改变");
            File.WriteAllText(b, "新增槽位");
            string link = Path.Combine(tempRoot, "linked");
            if ((CreateSymbolicLink(link, saves, 3) || CreateSymbolicLink(link, saves, 1)) &&
                Directory.Exists(link) && (File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0)
                Refuse(() => engine.Apply(new[] { Plan(a, link) }, ""), "符号链接");
            else Console.WriteLine("SKIP symlink (not enabled for current account)");

            // Block Windows ReplaceFile after the first copy to simulate an interruption.
            using (var hold = File.Open(c, FileMode.Open, FileAccess.Read, FileShare.Read))
                Refuse(() => engine.Apply(mixed, ""), "写入期间被占用");
            var pending = engine.History().Single();
            Assert(File.Exists(add.To) && pending.Title.Contains("未完成"), "保留中断记录");
            engine.Undo(pending.Id);
            Assert(!File.Exists(add.To) && Hash(c) == original && !engine.History().Any(), "可恢复部分写入");
            var reverse = Plan(c, app);
            var bidirectional = engine.Apply(new[] { add, reverse }, "两向同步");
            Assert(Hash(a) == original && Hash(add.To) == Hash(b), "双向同步");
            engine.Undo(bidirectional.Id);
            Assert(Hash(a) == replace.SourceHash && !File.Exists(add.To), "双向撤销");

            var full = new SyncEngine(backups, _ => 0);
            Assert(Refuse(() => full.Apply(mixed, "磁盘不足"), "备份空间不足").Contains("空间不足") &&
                !File.Exists(add.To) && Hash(c) == original && !engine.History().Any(), "同步前空间检查");
            var limited = engine.Apply(new[] { replace }, "恢复空间检查");
            Assert(Refuse(() => full.Undo(limited.Id), "恢复空间不足").Contains("空间不足") &&
                Hash(c) == Hash(a) && engine.History().Single().Title == limited.Title, "撤销前空间检查");
            engine.Undo(limited.Id);

            var interrupted = engine.Apply(mixed, "中断后继续");
            using (var hold = File.Open(c, FileMode.Open, FileAccess.Read, FileShare.Read))
                Refuse(() => engine.Undo(interrupted.Id), "撤销时文件被占用");
            Assert(!File.Exists(add.To) && Hash(c) == Hash(a) &&
                engine.History().Single().Title.Contains("未完成"), "中断的撤销可定位");
            new SyncEngine(backups).Undo(interrupted.Id);
            Assert(Hash(c) == original && !engine.History().Any(), "重启后继续撤销");

            string snapshots = Directory.CreateDirectory(Path.Combine(tempRoot, "Snapshots")).FullName;
            string side = Directory.CreateDirectory(Path.Combine(snapshots, "test", "A")).FullName;
            Refuse(() => engine.Apply(new[] { Plan(a, side) }, "快照"), "快照禁止作为目标");
            var shortName = new StringBuilder(1024);
            if (GetShortPathName(snapshots, shortName, shortName.Capacity) > 0 &&
                !string.Equals(Path.GetFileName(shortName.ToString()), "Snapshots", StringComparison.OrdinalIgnoreCase))
            {
                string alias = Path.Combine(shortName.ToString(), "test", "B");
                Refuse(() => engine.Apply(new[] { Plan(a, alias) }, "别名"), "快照短路径下禁止创建新目录");
                Assert(!Directory.Exists(alias), "拒绝短路径写入");
            }
            else Console.WriteLine("SKIP snapshot 8.3 alias (unavailable on volume)");
            var source = Path.Combine(side, Path.GetFileName(a));
            File.Copy(a, source);
            var snapshot = engine.Apply(new[] { Plan(source, saves) }, "快照恢复");
            Assert(Hash(c) == Hash(a), "快照可以作为来源");

            // Simulate a version 1.0 batch with no Format field or manifest copy.
            string oldId = Guid.NewGuid().ToString("N");
            var legacy = Directory.CreateDirectory(Path.Combine(backups, oldId)).FullName;
            var oldPlan = Plan(b, updated);
            File.Copy(b, oldPlan.To);
            File.Copy(b, Path.Combine(legacy, "0001.after.bak"));
            string active = Path.Combine(legacy, "active.json");
            string oldJson = new JavaScriptSerializer().Serialize(new {
                UtcTicks = DateTime.UtcNow.Ticks, Title = "1.0", Items = new[] { oldPlan }
            });
            File.WriteAllText(active, "{");
            Assert(engine.History().Count == 2 && engine.History().Single(x => x.Id == oldId).Problem != null,
                "损坏的记录显式报告且不影响其他记录");
            Refuse(() => engine.Undo(oldId), "拒绝损坏清单");
            File.WriteAllText(active, oldJson);
            Assert(engine.History().Single(x => x.Id == oldId).Problem == null, "识别旧格式");
            engine.Undo(oldId);
            Assert(!File.Exists(oldPlan.To), "可以撤销旧版批次");

            var batch = Path.Combine(backups, snapshot.Id);
            var current = Path.Combine(batch, "active.json");
            string savedJson = File.ReadAllText(current);
            File.WriteAllText(current, savedJson.Replace("快照恢复", "意外修改"));
            Assert(engine.History().Single().Problem != null, "有效 JSON 意外损坏");
            Refuse(() => engine.Undo(snapshot.Id), "清单不一致禁止撤销");
            Assert(Hash(c) == Hash(a), "拒绝后保留原状");
            File.Copy(Path.Combine(batch, "manifest.bak"), current, true);
            engine.Undo(snapshot.Id);
            Assert(!engine.History().Any() && Hash(c) == original && Hash(source) == Hash(a), "恢复清单后可撤销");
            EditTests(tempRoot);
        }
    }
}
