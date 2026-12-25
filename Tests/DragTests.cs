using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SaveManager
{
    partial class Manager
    {
        // Raise routed mouse events against real controls in the isolated WPF window.
        // Inject coordinates and capture state without moving the user's desktop pointer.
        sealed class TestPointer : CardPointer
        {
            public Point Point;
            public bool Captured;
            public override Point Position(MouseEventArgs e,Window window) => Point;
            public override bool Held(MouseEventArgs e) => true;
            public override bool Capture(Window window) => Captured = true;
            public override void Release(Window window) => Captured = false;
        }

        readonly TestPointer input = new TestPointer();

        internal Manager(string home,string app,string install) : this(home,false)
        {
            appRoot = app;
            defaultRoots = () => new[] {install};
            pointer = input;
        }

        static void Require(bool ok,string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        void Until(Func<bool> done,string name)
        {
            var timeout = DateTime.UtcNow.AddSeconds(10);
            while (!done())
            {
                if (DateTime.UtcNow >= timeout) throw new TimeoutException(name);
                var frame = new DispatcherFrame();
                Window.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false),DispatcherPriority.ApplicationIdle);
                Dispatcher.PushFrame(frame);
                System.Threading.Thread.Sleep(12);
            }
            Window.UpdateLayout();
        }

        void WaitFrame()
        {
            var end = DateTime.UtcNow.AddMilliseconds(170);
            Until(() => DateTime.UtcNow >= end,"render");
        }

        static void SnapDrag(Window window,string path)
        {
            window.UpdateLayout();
            var surface = new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
            surface.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(surface));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }

        Point Center(FrameworkElement element) =>
            element.TranslatePoint(new Point(element.ActualWidth/2,element.ActualHeight/2),Window);

        void Press(Button source)
        {
            input.Point = Center(source);
            source.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent });
            Require(slotDrag?.Source == source && !input.Captured,"Mouse down on card");
        }

        void MoveOver(FrameworkElement target)
        {
            input.Point = Center(target);
            Window.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount)
                { RoutedEvent = Mouse.PreviewMouseMoveEvent });
            Require(slotDrag?.Ghost != null && input.Captured,"Drag capture");
        }

        void Release()
        {
            Window.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseUpEvent });
            Require(slotDrag == null && !input.Captured && Get<Canvas>("DragLayer").Children.Count == 0,"Release drag");
        }

        static void Activate(Button control)
        {
            Require(control.IsEnabled,"Expected enabled action " + control.Content);
            control.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        }

        static Button ActionButton(Window modal,int index)
        {
            var dock = (DockPanel)modal.Content;
            return (Button)((StackPanel)((DockPanel)dock.Children[1]).Children[0]).Children[index];
        }

        internal void StartDragTests(string root)
        {
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            Window.WindowStartupLocation = WindowStartupLocation.Manual;
            Window.Left = -6400;
            Window.Top = -4500;
            Window.ShowInTaskbar = false;
            Window.ShowActivated = false;
            Window.Show();
            var start = Scan();
            Until(() => start.IsCompleted,"initial isolated scan");
            start.GetAwaiter().GetResult();
            WaitFrame();
            Require(games.Count == 1 && slots.Count == 1 && a.Mirror != null && pageGrid.Children.Count == 6 &&
                dropCells.Count == 5 && book.At(1,1)?.Id == "1-1","isolated page");
            SnapDrag(Window,Path.Combine(root,"empty.png"));
            var original = sync.History().Count;
            var source = tiles.Single().Control;
            Press(source);
            input.Point.X += 1;
            Window.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount)
                { RoutedEvent = Mouse.PreviewMouseMoveEvent });
            Require(!input.Captured,"Click tolerance");
            Release();
            Press(source);
            MoveOver(dropCells.Keys.First());
            CancelSlotDrag();
            Require(!input.Captured && slotDrag == null,"cancel drag");
            Press(source);
            MoveOver(dropCells.Keys.First());
            MoveOver(source);
            Release();
            WaitFrame();
            Require(Window.OwnedWindows.Count == 0 && sync.History().Count == original,"Self drop should not open editor");
            Press(source);
            MoveOver(dropCells.Keys.First());
            Release();
            bool cancelled = false;
            Window.Dispatcher.BeginInvoke(new Action(() => {
                var editor = Window.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                Activate(ActionButton(editor,0));
                cancelled = true;
            }),DispatcherPriority.ApplicationIdle);
            Until(() => cancelled,"cancel editor");
            Require(sync.History().Count == original && !File.Exists(Path.Combine(a.Path,"1-2-LT1.save")),"cancelled drag wrote a save");
            Console.WriteLine("WPF drag click tolerance, cancel, reject self drop and dismiss dialog passed.");
        }

        internal BackupInfo TestOccupied(string root,bool? swap)
        {
            var refresh = Scan();
            Until(() => refresh.IsCompleted,"reload both occupied slots");
            refresh.GetAwaiter().GetResult();
            TurnPage(1);
            WaitFrame();
            var before = sync.History().Select(r => r.Id).ToList();
            var first = tiles.Single(t => t.Slot.Id == "1-1");
            var second = tiles.Single(t => t.Slot.Id == "1-2");
            var left = first.Slot.Best.Hash;
            var right = second.Slot.Best.Hash;
            Require(left != right,"need two separate story branches");
            var operation = !swap.HasValue ? "cancel" : swap.Value ? "swap" : "overwrite";
            Press(first.Control);
            MoveOver(second.Control);
            Require(slotDrag.Occupied == second.Control && slotDrag.Target == null,"occupied target highlight");
            Release();
            bool done = false;
            Window.Dispatcher.BeginInvoke(new Action(() => {
                var popup = Window.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                Require(popup.Title.StartsWith("目标位置已有存档"),"occupied choice dialog");
                WaitFrame();
                SnapDrag(popup,Path.Combine(root,"occupied-" + operation + ".png"));
                if (!swap.HasValue)
                {
                    Require(ActionButton(popup,0).Content.ToString() == "取消","separate cancel button");
                    Activate(ActionButton(popup,0));
                    done = true;
                    return;
                }
                var body = (StackPanel)((ScrollViewer)((DockPanel)popup.Content).Children[2]).Content;
                var options = ((Grid)body.Children[3]).Children.OfType<Button>().ToList();
                Require(options.Count == 2 && options.All(button => button.IsEnabled),"two choices enabled");
                Window.Dispatcher.BeginInvoke(new Action(() => {
                    var review = popup.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                    Require(review.Title.StartsWith(swap.Value ? "确认交换" : "确认覆盖"),"review correct operation");
                    SnapDrag(review,Path.Combine(root,"review-" + operation + ".png"));
                    Activate(ActionButton(review,1));
                    done = true;
                }),DispatcherPriority.ApplicationIdle);
                Activate(options.Single(button => button.Name == (swap.Value ? "SwapChoice" : "OverwriteChoice")));
            }),DispatcherPriority.ApplicationIdle);
            Until(() => done && !writing && scanning == null,"occupied dialog and refresh");
            WaitFrame();
            Require(book.At(1,1).Best.Hash == (swap == true ? right : left) &&
                book.At(1,2).Best.Hash == (swap.HasValue ? left : right),"wrong result after " + operation);
            var batches = sync.History().Where(batch => !before.Contains(batch.Id)).ToList();
            Require(!swap.HasValue ? batches.Count == 0 : batches.Single().Count == (swap.Value ? 6 : 3),"batch count");
            Console.WriteLine("WPF occupied drop " + operation + " passed.");
            return batches.SingleOrDefault();
        }

        internal BackupInfo DragAndConfirm(string id,int page,int pos,SlotAction mode,string root)
        {
            var before = sync.History().Select(r => r.Id).ToList();
            var tile = tiles.Single(t => t.Slot.Id == id);
            var source = tile.Control;
            var hash = tile.Slot.Best.Hash;
            Press(source);
            if (page != manualPage)
            {
                var nav = pageLinks.First(e => e.Value == page && e.Key.Content is TextBlock t && t.Text == page.ToString());
                MoveOver(nav.Key);
                Until(() => manualPage == page,"page hover");
                WaitFrame();
                Require(input.Captured && slotDrag != null && dropCells.Count == 6,"cross-page capture and empty page");
            }
            var cell = dropCells.Single(x => x.Value == pos).Key;
            MoveOver(cell);
            Require(slotDrag.Target == cell,"drop highlight");
            WaitFrame();
            SnapDrag(Window,Path.Combine(root,"drag-" + mode + ".png"));
            Release();
            bool confirmed = false;
            Window.Dispatcher.BeginInvoke(new Action(() => {
                var popup = Window.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                Require(popup.Title.StartsWith($"放到第 {page} 页第 {pos} 格"),"fixed target " + popup.Title);
                var body = (StackPanel)((ScrollViewer)((DockPanel)popup.Content).Children[2]).Content;
                var controls = (Grid)body.Children[2];
                Activate((Button)controls.Children[mode == SlotAction.Copy ? 0 : 1]);
                var apply = ActionButton(popup,1);
                Require(apply.Content.ToString() == "核对" + ActionName(mode),"operation");
                WaitFrame();
                SnapDrag(popup,Path.Combine(root,"choose-" + mode + ".png"));
                Window.Dispatcher.BeginInvoke(new Action(() => {
                    var confirm = popup.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                    Require(confirm.Title.StartsWith("确认" + ActionName(mode)),"review");
                    Activate(ActionButton(confirm,1));
                    confirmed = true;
                }),DispatcherPriority.ApplicationIdle);
                Activate(apply);
            }),DispatcherPriority.ApplicationIdle);
            Until(() => confirmed && !writing && scanning == null,"confirm and reload");
            WaitFrame();
            var after = sync.History().Single(r => !before.Contains(r.Id));
            Require(after.Count == (mode == SlotAction.Copy ? 3 : 6) && manualPage == page &&
                book.At(page,pos)?.Best.Hash == hash && slots.Any(s => s.Id == id) == (mode == SlotAction.Copy),
                "post-commit page, copies, data or original");
            SnapDrag(Window,Path.Combine(root,"after-" + mode + ".png"));
            Console.WriteLine($"WPF drag {mode}: {id} -> {page}-{pos}, verified {after.Count} file changes and page refresh.");
            return after;
        }
    }
}
