using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SaveManager
{
    partial class Manager
    {
        void TestGalleryRoutes(Action<Window> hide, Action<FrameworkElement,string> snap)
        {
            const string root = @"E:\Games\Harbor-2";
            var install = new GameLaunch { Shelf = new Shelf { Where = new Location { GameRoot = root } } };
            var data = new GalleryReport {
                verified = true, version = "2.1", saveId = "Harbor",
                enabled = new[] { "Image shore", "Replay harbor" },
                entries = new[] {
                    new GalleryEntry { kind="图片画廊", name="海岸 · 黎明", fields=new[]{"Image shore"} },
                    new GalleryEntry { kind="图片画廊", name="灯塔 · 夜晚", fields=new[]{"Image night"} },
                    new GalleryEntry { kind="剧情回放", name="旧港的约定", fields=new[]{"Replay harbor","persistent.gallery_harbor"} },
                    new GalleryEntry { kind="剧情回放", name="返航", fields=new[]{"Replay voyage","persistent.gallery_voyage"} }
                }
            };
            Snapshot Route(string label, params string[] fields)
            {
                var part = new SnapshotPart { Generated=true, GameRoot=root, SaveId=data.saveId, Version=data.version,
                    GalleryFields=fields, Files={ ["1-2-LT1.save"]="fixture" } };
                return new Snapshot { Favorite=true, Label=label, UtcTicks=new DateTime(2025,11,2).Ticks, Parts={part} };
            }
            var otherRoot = Route("不同安装","Image night");
            otherRoot.Parts[0].GameRoot = root+"-other";
            var otherVersion = Route("不同版本","Image night");
            otherVersion.Parts[0].Version = "2.2";
            var otherGame = Route("不同游戏","Image night");
            otherGame.Parts[0].SaveId = "Cove";
            var removed = Route("已移除","Image night");
            removed.Removed = true;
            var regular = Route("普通收藏","Image night");
            regular.Parts[0].Generated = false;
            var routes = GalleryRoute.Match(install,data,new[] {
                otherRoot, otherVersion, otherGame, removed, regular, Route("旧版",null),
                Route("字段不齐","Replay voyage","persistent.gallery_Voyage"),
                Route("日出","Image shore"), Route("夜游","Image night"),
                Route("第 2 章末 · 旧港的约定","Image shore","Replay harbor","persistent.gallery_harbor","Replay voyage")
            });
            Require(routes.Length==3 && routes[0].Pending.Length==0 && routes[1].Pending.Single()==data.entries[1] &&
                routes[2].Pending.Single()==data.entries[2], "Only same-version complete route fields, excluding open items");

            GallerySelection commit = null;
            var picker = GalleryPicker(data,new[]{root+@"\game\saves\persistent"}, value=>commit=value, routes);
            hide(picker.Win);
            IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject
            {
                for (int i=0; i<VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    var child = VisualTreeHelper.GetChild(parent,i);
                    if (child is T typed) yield return typed;
                    foreach (var next in Children<T>(child)) yield return next;
                }
            }
            Button Find(string name)
            {
                picker.Win.UpdateLayout();
                return Children<Button>(picker.Win).Single(b=>b.IsVisible && b.Content as string==name);
            }
            void Press(string name)
            {
                var button=Find(name);
                Require(button.IsEnabled,name+" should be enabled");
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
            Require(!Find("按路线勾选").IsEnabled && !Find("解锁所选").IsEnabled,"No default selection");
            var source = Children<ComboBox>(picker.Win).Single();
            source.SelectedIndex = 1;
            Require(!Find("按路线勾选").IsEnabled,"Already unlocked");
            source.SelectedIndex = 2;
            Press("按路线勾选");
            var search = Children<TextBox>(picker.Win).Single();
            search.Text = "灯塔";
            source.SelectedIndex = 3;
            Require(!Find("解锁所选").IsEnabled,"Do not keep stale checks after changing route");
            Press("按路线勾选");
            Require(search.Text=="" && !Find("回锁所选").IsEnabled && commit==null,"Replace previous choice without relocking");
            snap(picker.Win,"gallery-by-route");
            Press("解锁所选");
            Require(commit==null,"Route filter must not bypass review");
            Press("返回选择");
            Press("解锁所选");
            Press("备份并解锁");
            Require(!commit.relock && commit.fields.SequenceEqual(data.entries[2].fields),"No partial, unrelated or already open entries");
            Console.WriteLine("Route gallery filtering, isolation, replacement and explicit confirmation passed.");
        }
    }
}
