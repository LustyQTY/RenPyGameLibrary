using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SaveManager
{
    partial class Manager
    {
        void CheckDirectoryControls(Action<FrameworkElement,string> snap)
        {
            void Open(Popup p)
            {
                p.Win.WindowStartupLocation = WindowStartupLocation.Manual;
                p.Win.Left = -6200;
                p.Win.Top = -3000;
                p.Win.ShowActivated = false;
                p.Win.Show();
                p.Win.UpdateLayout();
            }
            void Invoke(Button button)
            {
                Require(button.IsEnabled && button.Visibility == Visibility.Visible,"Unavailable button " + button.Content);
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
            var before = prefs.Roots;
            const string first = @"F:\My Games\CloudLetters";
            const string second = @"F:\My Games\Harbor";
            var answers = new Queue<string>(new[] { null, second, second.ToUpperInvariant(), second });
            int refreshes = 0;
            string added = null;
            Popup dialog = null;
            Button ActionButton(string path) => ((StackPanel)dialog.Win.FindName("RootRows")).Children.OfType<DockPanel>()
                .SelectMany(x=>x.Children.OfType<Button>()).Single(b=>(string)b.Tag==path);
            Button Named(string name) => (Button)dialog.Win.FindName("Root"+name);
            void SettingsDialog()
            {
                dialog = SettingsWindow(w=>answers.Dequeue(),(all,path)=>{
                    Require(!all,"Directory edit unexpectedly triggered a full scan");
                    refreshes++;
                    added = path;
                });
                Open(dialog);
            }
            try
            {
                prefs.Roots = new List<string> {first};
                prefs.Save(config);
                SettingsDialog();
                Invoke(Named("Add"));
                Require(dialog.Win.IsVisible && !Named("Cancel").IsVisible,"Folder picker cancellation");
                Invoke(ActionButton(first));
                Require((string)ActionButton(first).Content=="撤回移除","Removal should be reversible");
                Invoke(ActionButton(first));
                Require(Named("Cancel").Visibility==Visibility.Collapsed,"Undo leaves no changes");
                Invoke(Named("Add"));
                Invoke(Named("Add"));
                Require((string)ActionButton(second).Content=="取消添加","Path duplicates ignored");
                Invoke(ActionButton(first));
                snap(dialog.Win,"settings-pending");
                Remember();
                Require(Preferences.Load(config).Roots.SequenceEqual(new[] {first}),"Uncommitted roots leaked into preferences");
                Invoke(Named("Cancel"));
                Require(refreshes==0 && prefs.Roots.SequenceEqual(new[] {first}),"Discard changed preferences");
                SettingsDialog();
                Invoke(Named("Add"));
                Invoke(ActionButton(first));
                Invoke(Named("Save"));
                Require(refreshes==1 && added==second && Preferences.Load(config).Roots.SequenceEqual(new[] {second}),
                    "Commit must refresh once with the newly added folder");
                SettingsDialog();
                Invoke(ActionButton(second));
                dialog.Close();
                Require(refreshes==1 && prefs.Roots.SequenceEqual(new[] {second}),"Closing should discard changes");
            }
            finally
            {
                if (dialog?.Win.IsVisible==true) dialog.Close();
                prefs.Roots = before;
                prefs.Save(config);
            }
            var picker = PickWindow(false);
            Open(picker);
            var search = (TextBox)picker.Win.FindName("PairSearch");
            var empty = (TextBlock)picker.Win.FindName("PairEmpty");
            int VisibleRows() => picker.List.Children.OfType<Button>().Count(row=>row.Visibility==Visibility.Visible);
            int count = VisibleRows();
            var left = a;
            var right = b;
            search.Text = "nonexistent-test-id";
            Require(empty.Visibility==Visibility.Visible && VisibleRows()==0,"Missing empty state in directory picker");
            search.Text = games[1].Shelves[0].Title.ToLowerInvariant();
            Require(empty.Visibility==Visibility.Collapsed && VisibleRows()>0 && VisibleRows()<count,"Name filter");
            snap(picker.Win,"choose-search");
            search.Text = right.Path.ToLowerInvariant();
            Require(VisibleRows()>0 && VisibleRows()<count,"Path filter");
            Invoke((Button)picker.Win.FindName("PairClear"));
            Require(VisibleRows()==count && search.Text.Length==0,"Reset directory filter");
            picker.Close();
            Require(a==left && b==right,"Filtering changed selected directories");
            Console.WriteLine("Directory draft, undo, commit, cancellation, duplicate paths and pair filtering passed.");
        }
    }
}
