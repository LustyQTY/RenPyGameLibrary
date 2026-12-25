using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace SaveManager
{
    partial class Manager
    {
        // The mouse stays inside this window. No shell file drag, clipboard data or
        // external drop payload ever participates in a slot edit.
        class CardPointer
        {
            public virtual Point Position(MouseEventArgs e,Window window) => e.GetPosition(window);
            public virtual bool Held(MouseEventArgs e) => e.LeftButton == MouseButtonState.Pressed;
            public virtual bool Capture(Window window) => window.CaptureMouse();
            public virtual void Release(Window window) { if (window.IsMouseCaptured) window.ReleaseMouseCapture(); }
        }

        sealed class SlotDrag
        {
            public Slot Slot;
            public Button Source;
            public Button Occupied;
            public Point Start, Point;
            public Border Ghost, Target;
            public TextBlock Hint;
            public Button Hover;
            public DateTime SwitchAt;
        }

        CardPointer pointer = new CardPointer();
        SlotDrag slotDrag;
        readonly DispatcherTimer dragTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        Button CardAt(Point point,Slot source) => UnderPointer<Button>(point,
            button => button.Tag is Slot other && other != source && OccupiedDrop.Issue(source,other) == null);

        static void HighlightCard(Button card,bool active)
        {
            if (card?.Template?.FindName("TargetRing",card) is Border ring) ring.Visibility = Show(active);
        }

        T UnderPointer<T>(Point point,Func<T,bool> accept) where T : FrameworkElement
        {
            var element = Window.InputHitTest(point) as DependencyObject;
            while (element is Visual)
            {
                if (element is T hit && accept(hit)) return hit;
                element = VisualTreeHelper.GetParent(element);
            }
            return null;
        }

        void WireSlotDrag()
        {
            Window.PreviewMouseLeftButtonDown += (_,e) => {
                CancelSlotDrag();
                if (book == null || book.Problem != null || scanning != null || writing) return;
                Point point = pointer.Position(e,Window);
                var source = UnderPointer<Button>(point,b => b.Tag is Slot);
                if (source?.Tag is Slot slot && OccupiedDrop.Usable(slot) && slots.Contains(slot))
                    slotDrag = new SlotDrag { Slot = slot, Source = source, Start = point };
                // The Button keeps its normal focus, click and keyboard behavior until the threshold.
            };
            Window.PreviewMouseMove += (_,e) => {
                var drag = slotDrag;
                if (drag == null) return;
                if (!pointer.Held(e) || writing || scanning != null) { CancelSlotDrag(); return; }
                drag.Point = pointer.Position(e,Window);
                if (drag.Ghost == null)
                {
                    if (Math.Abs(drag.Point.X-drag.Start.X) < SystemParameters.MinimumHorizontalDragDistance &&
                        Math.Abs(drag.Point.Y-drag.Start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                    if (!pointer.Capture(Window)) { CancelSlotDrag(); return; }
                    var picture = tiles.First(t => t.Control == drag.Source).Picture;
                    var thumb = new Border { Background = picture.Background, Width = 70, Height = 40, CornerRadius = new CornerRadius(5) };
                    var text = new StackPanel();
                    text.Children.Add(Text(drag.Slot.Title,14,OnPrimary,true));
                    drag.Hint = Text("拖到空位",12,"GhostHint");
                    text.Children.Add(Space(drag.Hint,t:2));
                    drag.Ghost = Box(Row(thumb,Space(text,l:10)),"GhostFill",10,new Thickness(9));
                    drag.Source.Opacity = .54;
                    Get<Canvas>("DragLayer").Children.Add(drag.Ghost);
                    dragTimer.Start();
                }
                e.Handled = true;
                TrackSlot(drag);
            };
            Window.PreviewMouseLeftButtonUp += (_,e) => {
                var drag = slotDrag;
                if (drag == null) return;
                if (drag.Ghost == null) { CancelSlotDrag(); return; }
                e.Handled = true;
                var point = pointer.Position(e,Window);
                var cell = UnderPointer<Border>(point,dropCells.ContainsKey);
                var other = CardAt(point,drag.Slot)?.Tag as Slot;
                CancelSlotDrag();
                if (other != null)
                {
                    Window.Dispatcher.BeginInvoke(new Action(() => {
                        if (!Window.IsVisible || scanning != null || writing ||
                            !slots.Contains(drag.Slot) || !slots.Contains(other)) return;
                        OccupiedWindow(drag.Slot,other).Show();
                    }),DispatcherPriority.Input);
                    return;
                }
                if (cell == null || !dropCells.TryGetValue(cell,out int pos) || !Paged ||
                    !book.Free(manualPage,pos) || writing || scanning != null || !slots.Contains(drag.Slot)) return;
                int page = manualPage;
                // Finish mouse release before opening a modal. A refresh during that turn
                // invalidates the old Slot object, so it cannot affect a different game.
                Window.Dispatcher.BeginInvoke(new Action(() => {
                    if (!Window.IsVisible || !Paged || page != manualPage || !book.Free(page,pos) ||
                        !slots.Contains(drag.Slot) || scanning != null || writing) return;
                    OpenSlotEditor(drag.Slot,SlotAction.Copy,dropped:(page,pos));
                }),DispatcherPriority.Input);
            };
            Window.PreviewKeyDown += (_,e) => {
                if (slotDrag == null || e.Key != Key.Escape) return;
                e.Handled = true;
                CancelSlotDrag();
            };
            Window.Deactivated += (_,__) => CancelSlotDrag();
            Window.Closed += (_,__) => CancelSlotDrag();
            Window.LostMouseCapture += (_,e) => { if (e.OriginalSource == Window) CancelSlotDrag(); };
            dragTimer.Tick += (_,__) => DragTick();
        }

        void DragTick()
        {
            var drag = slotDrag;
            if (drag?.Ghost == null) return;
            if (drag.Hover != null)
            {
                if (DateTime.UtcNow >= drag.SwitchAt && pageLinks.TryGetValue(drag.Hover,out int page))
                {
                    drag.Hover = null;
                    TurnPage(page,true);
                    drag.Hint.Text = $"第 {page} 页";
                }
                return;
            }
            var scroll = Get<ScrollViewer>("Scroll");
            var p = Window.TranslatePoint(drag.Point,scroll);
            if (p.X < 0 || p.X > scroll.ActualWidth || p.Y < -25 || p.Y > scroll.ActualHeight+20) return;
            int dy = p.Y < 32 ? -17 : p.Y > scroll.ActualHeight-32 ? 17 : 0;
            if (dy == 0 || dy < 0 && scroll.VerticalOffset <= 0 || dy > 0 && scroll.VerticalOffset >= scroll.ScrollableHeight) return;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset+dy);
            scroll.UpdateLayout();
            TrackSlot(drag);
        }

        static void Highlight(Border cell,bool active)
        {
            if (cell == null) return;
            var outline = (Rectangle)((Grid)cell.Child).Children[0];
            outline.Fill = Paint(active ? "DropFill" : "EmptyFill");
            outline.Stroke = Paint(active ? Accent : "EmptyLine");
            outline.StrokeThickness = active ? 2.2 : 1.2;
        }

        void TrackSlot(SlotDrag drag)
        {
            var point = drag.Point;
            Canvas.SetLeft(drag.Ghost,Math.Max(0,Math.Min(point.X+15,Window.ActualWidth-222)));
            Canvas.SetTop(drag.Ghost,Math.Max(0,point.Y+134 < Window.ActualHeight ? point.Y+32 : point.Y-96));
            var cell = UnderPointer<Border>(point,dropCells.ContainsKey);
            if (drag.Target != cell)
            {
                Highlight(drag.Target,false);
                Highlight(cell,true);
                drag.Target = cell;
            }
            var card = CardAt(point,drag.Slot);
            if (card != drag.Occupied)
            {
                HighlightCard(drag.Occupied,false);
                HighlightCard(card,true);
                drag.Occupied = card;
            }
            var link = UnderPointer<Button>(point,pageLinks.ContainsKey);
            if (drag.Hover != link)
            {
                if (drag.Hover != null) drag.Hover.ClearValue(Control.BackgroundProperty);
                drag.Hover = link;
                if (link != null)
                {
                    link.Background = Paint("PageHover");
                    drag.SwitchAt = DateTime.UtcNow.AddMilliseconds(550);
                }
            }
            drag.Hint.Text = cell != null ? $"放到 {manualPage}-{dropCells[cell]}" :
                card != null ? "松开后覆盖或交换" :
                link != null ? $"停留翻到第 {pageLinks[link]} 页" : Paged ? "拖至空位、存档或页码" : "拖到其他存档";
        }

        void CancelSlotDrag()
        {
            var drag = slotDrag;
            slotDrag = null;
            if (drag?.Ghost == null) return;
            dragTimer.Stop();
            Highlight(drag.Target,false);
            HighlightCard(drag.Occupied,false);
            drag.Source.Opacity = 1;
            drag.Hover?.ClearValue(Control.BackgroundProperty);
            Get<Canvas>("DragLayer").Children.Clear();
            pointer.Release(Window);
        }
    }
}
