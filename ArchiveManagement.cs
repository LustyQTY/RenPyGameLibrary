using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SaveManager
{
    public sealed partial class SnapshotStore
    {
        internal string RemovedRoot => Path.Combine(root,"Removed");
        static string Revision(string index)
        {
            using var sha=SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(index)));
        }

        // Two open managers may be displaying the same record. Serialize writes
        // to its two possible locations, then validate the selected revision.
        FileStream Lock(Snapshot item)
        {
            if (item==null || item.Problem!=null || string.IsNullOrEmpty(item.Revision))
                throw new InvalidDataException("这条记录无法验证，请刷新后重试。");
            var path=Folder(item.Id)+".lock";
            NoLinks(path);
            return new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
        }

        Snapshot Current(Snapshot item)
        {
            var live=Read(item.Id,item.Removed);
            if(live.Revision!=item.Revision)
                throw new IOException("记录已被更改，请刷新后重试。");
            return live;
        }

        public Snapshot Rename(Snapshot item,string label)
        {
            label=label?.Trim();
            if(string.IsNullOrWhiteSpace(label) || label.Length>80 || label.Any(char.IsControl))
                throw new ArgumentException("请输入 1 至 80 个字的名称。");
            using var guard=Lock(item);
            var live=Current(item);
            if(live.Removed)throw new InvalidOperationException("请先还原记录。");
            if(live.Label==label)return live;
            var path=Path.Combine(Folder(live.Id),"index.json");
            var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            live.Label=label;
            string index=Json().Serialize(live);
            bool created=false;
            try
            {
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    using var writer=new StreamWriter(stream);
                    writer.Write(index);
                    writer.Flush();
                    stream.Flush(true);
                }
                Current(item);
                File.Replace(temp,path,null);
                created=false;
            }
            finally { if(created) File.Delete(temp); }
            live.Revision=Revision(index);
            return live;
        }

        // The manifest's original paths are display-only. Only accept the exact
        // two-level layout owned by the library, with no extra files or links.
        List<string> Inventory(Snapshot record,bool verifyContents)
        {
            string dir=Folder(record.Id,null,record.Removed);
            void Exact(string parent,IEnumerable<string> names)
            {
                var expected=new HashSet<string>(names,Library.IgnoreCase);
                foreach(var path in Directory.EnumerateFileSystemEntries(parent))
                {
                    NoLinks(path);
                    if(!expected.Remove(Path.GetFileName(path)))
                        throw new IOException("副本目录中有额外的文件，操作已停止。请先核对副本文件夹。");
                }
                if(expected.Count>0)throw new IOException("副本中的文件不完整，请先检查文件夹。");
            }
            Exact(dir,record.Parts.Select(p=>p.Side).Concat(new[]{"index.json"}));
            var files=new List<string>();
            foreach(var part in record.Parts)
            {
                string sub=Folder(record.Id,part.Side,record.Removed);
                Exact(sub,part.Files.Keys);
                foreach(var pair in part.Files)
                {
                    var path=Path.Combine(sub,pair.Key);
                    if(!File.Exists(path))throw new IOException("副本中的文件已变化。");
                    if(verifyContents)CheckEntry(SaveReader.Read(path),pair.Value);
                    files.Add(path);
                }
            }
            return files;
        }

        // Moving one directory on the same volume preserves conflicts, file
        // dates, generated-save metadata and the original snapshot identity.
        public Snapshot SetRemoved(Snapshot item,bool removed)
        {
            using var guard=Lock(item);
            var live=Current(item);
            if(live.Removed==removed)throw new InvalidOperationException("记录已在目标列表中。");
            Inventory(live,false);
            var from=Folder(live.Id,null,!removed);
            var to=Folder(live.Id,null,removed);
            if(removed)Directory.CreateDirectory(RemovedRoot);
            if(Directory.Exists(to) || File.Exists(to))
                throw new IOException("目标已存在同编号记录，未覆盖任何副本。");
            Directory.Move(from,to);
            live.Removed=removed;
            live.RemovedAt=removed ? DateTime.Now : (DateTime?)null;
            // Only the outer folder records the time of removal. Do not touch
            // the files' dates or turn a successful move into a reported failure.
            if(removed)
            {
                try { NoLinks(to); Directory.SetLastWriteTime(to,live.RemovedAt.Value); }
                catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException) { }
            }
            return live;
        }

        // Only the explicit, separately confirmed delete in the removed list
        // reaches this method. Never recursively delete an archive directory.
        public void DeleteRemoved(Snapshot item)
        {
            if(item?.Removed!=true)throw new InvalidOperationException("只能删除已移除的记录。");
            using var guard=Lock(item);
            var live=Current(item);
            var files=Inventory(live,true);
            var dir=Folder(live.Id,null,true);
            var index=Path.Combine(dir,"index.json");
            foreach(var path in files.Concat(new[]{index}))
            {
                if((File.GetAttributes(path) & FileAttributes.ReadOnly)!=0)
                    throw new IOException("副本中有只读文件，未删除。");
                using var check=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None);
            }
            Current(item);
            Inventory(live,false);
            foreach(var path in files){NoLinks(path);File.Delete(path);}
            foreach(var part in live.Parts)Directory.Delete(Folder(live.Id,part.Side,true),false);
            NoLinks(index);
            File.Delete(index);
            Directory.Delete(dir,false);
        }
    }
}
