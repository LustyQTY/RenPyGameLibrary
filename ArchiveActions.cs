using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SaveManager
{
    partial class Manager
    {
        static string RecordKind(Snapshot item) => item.Generated ? "路线档" : item.Favorite ? "收藏" : "快照";
        static string RemoveTitle(Snapshot item) => item.Favorite ? "取消收藏" : "移除快照";
        static string RestoreTitle(Snapshot item) => item.Favorite ? "恢复收藏" : "还原快照";
        static string RecordInfo(Snapshot item) =>
            $"{item.Game}    ·    {item.LocalTime:yyyy-MM-dd HH:mm}    ·    {item.Parts.Sum(p=>p.Files.Count)} 份存档";
        string ArchiveCover(Snapshot item)
        {
            var first=item.Parts[0];
            return Path.Combine(snapshots.Folder(item.Id,first.Side,item.Removed),first.Cover);
        }

        string EditArchiveName(Window owner,Snapshot item)
        {
            string kind=RecordKind(item);
            var p=Dialog("重命名"+kind,554,370,"只修改游戏库中的显示名称，存档文件名和保存时间保持不变。");
            p.Win.Owner=owner;
            var name=Field(item.Label);
            name.Name="ArchiveLabel";
            p.List.Children.Add(Paragraph(RecordInfo(item)));
            p.List.Children.Add(Space(Text(kind+"名称",14,Ink,true),t:18,b:6));
            p.List.Children.Add(name);
            var hint=Text("",13,Muted);
            p.Bottom.Children.Add(hint);
            var save=Button("保存名称",()=>p.Win.DialogResult=true,"Primary");
            save.Name="ArchiveSave";
            save.IsDefault=true;
            void Check()
            {
                string text=name.Text.Trim();
                save.IsEnabled=text.Length>0 && text.Length<=80 && text!=item.Label && !text.Any(char.IsControl);
                hint.Text=text.Length==0 ? "名称不能为空" : $"{name.Text.Length} / 80";
            }
            name.TextChanged+=(_,__)=>Check();
            Check();
            p.Actions.Children.Add(Button("取消",p.Close));
            p.Actions.Children.Add(Space(save,l:8));
            p.Win.ContentRendered+=(_,__)=>{name.Focus();name.SelectAll();};
            return p.Win.ShowDialog()==true ? name.Text.Trim() : null;
        }

        bool ConfirmRemoval(Window owner,Snapshot item)
        {
            bool permanent=item.Removed;
            string action=permanent ? "永久删除" : RemoveTitle(item);
            string kind=RecordKind(item);
            var p=Dialog(permanent ? "永久删除这份"+kind+"？" : action+"？",566,386,
                permanent ? "只删除游戏库里的这份副本。游戏存档和其他备份不会改动。" :
                    "记录会移到「已移除」，随时可以还原。游戏里的存档不会改动。");
            p.Win.Owner=owner;
            var panel=new DockPanel();
            var part=item.Parts[0];
            panel.Children.Add(Space(Cover(ArchiveCover(item),part.Files[part.Cover],p.Win,116),r:13));
            var info=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            var name=Text(item.Label,16,Ink,true);
            name.ToolTip=item.Label;
            info.Children.Add(name);
            info.Children.Add(Space(Paragraph(RecordInfo(item)),t:6));
            panel.Children.Add(info);
            p.List.Children.Add(Surface(panel,12));
            p.List.Children.Add(Space(Paragraph(permanent ?
                "此操作无法撤销。如果游戏里已没有这份进度，请先还原并另存。" :
                item.Generated ? "如果还没写入游戏档位，可以先保留这份路线档。" :
                item.Parts.Count==2 ? "快照中的 A、B 两个位置会一起移除。" : "还原时会保留原来的名称和日期。",
                permanent ? Danger : Muted),t:12));
            var cancel=Button("返回",p.Close);
            var confirm=Button(action,()=>p.Win.DialogResult=true,permanent ? null : "Primary");
            confirm.Name="ArchiveConfirm";
            if(permanent)confirm.Foreground=Paint(Danger);
            p.Actions.Children.Add(cancel);
            p.Actions.Children.Add(Space(confirm,l:10));
            p.Bottom.Children.Add(new Border());
            p.Win.ContentRendered+=(_,__)=>cancel.Focus();
            return p.Win.ShowDialog()==true;
        }

        // Never infer a favourite from the slot number alone. A reused slot
        // may point to a different branch, even in the very same game.
        static Snapshot MatchingFavorite(IEnumerable<Snapshot> records,Shelf shelf,SaveEntry entry)
        {
            string file=Path.GetFileName(entry.Path);
            return records.FirstOrDefault(r=>r.Problem==null && !r.Removed && r.Favorite && !r.Generated &&
                r.Parts.Any(part=>part.Files.Count==1 && part.Files.TryGetValue(file,out var hash) &&
                    Library.IgnoreCase.Equals(hash,entry.Hash) &&
                    (Library.IgnoreCase.Equals(part.OriginalPath,shelf.Path) ||
                    !string.IsNullOrEmpty(part.SaveId) && Library.IgnoreCase.Equals(part.SaveId,shelf.Where.SaveId))));
        }

        void BindFavorites(Popup p,List<(Button Button,Shelf Shelf,SaveEntry Entry)> controls)
        {
            if(controls.Count==0)return;
            var note=Text("已取消收藏，可在「已移除」找回。",13,Success);
            var undo=new Button { Name="FavoriteUndo",Content="撤销",Style=(Style)Window.Resources["Plain"],Foreground=Paint(Accent) };
            var feedback=Row(note,Space(undo,l:6));
            feedback.Visibility=Visibility.Collapsed;
            p.Header.Children.Add(feedback);
            Snapshot removed=null;
            async void Move(Snapshot record)
            {
                try
                {
                    if(!record.Removed && !ConfirmRemoval(p.Win,record))return;
                    p.Win.IsEnabled=false;
                    var result=await Task.Run(()=>snapshots.SetRemoved(record,!record.Removed));
                    removed=result.Removed ? result : null;
                    note.Text=result.Removed ? "已取消收藏，可在「已移除」找回。" : "已恢复收藏。";
                    undo.Visibility=Show(result.Removed);
                    feedback.Visibility=Visibility.Visible;
                }
                catch(Exception ex)
                {
                    if(p.Win.IsVisible)MessageBox.Show(p.Win,ex.Message,"收藏操作未完成");
                }
                finally{if(p.Win.IsVisible){p.Win.IsEnabled=true;Refresh();}}
            }
            undo.Click+=(_,__)=>{if(removed!=null)Move(removed);};
            async void Refresh()
            {
                foreach(var c in controls)c.Button.IsEnabled=false;
                try
                {
                    var list=await Task.Run(()=>snapshots.List());
                    if(!p.Win.IsVisible)return;
                    foreach(var c in controls)
                    {
                        var found=MatchingFavorite(list,c.Shelf,c.Entry);
                        var color=found==null ? Accent : Warning;
                        var label=found==null ? "收藏" : "已收藏";
                        c.Button.Tag=found;
                        c.Button.Content=Row(Icon(found==null ? "\uE734" : "\uE735",color,14),Space(Text(label,13,color),5));
                        c.Button.ToolTip=found==null ? "为这份进度单独保存一份副本" : "取消收藏「"+found.Label+"」";
                        System.Windows.Automation.AutomationProperties.SetName(c.Button,found==null ? "收藏" : "取消收藏");
                        c.Button.IsEnabled=true;
                    }
                }
                catch(Exception ex)
                {
                    foreach(var c in controls){c.Button.Content="无法读取收藏";c.Button.ToolTip=ex.Message;}
                }
            }
            foreach(var c in controls)
            {
                c.Button.Click+=(_,__)=>{
                    if(!(c.Button.Tag is Snapshot record)){CreateSnapshot(c.Entry,p);return;}
                    Move(record);
                };
            }
            p.Win.Loaded+=(_,__)=>Refresh();
        }
    }
}
