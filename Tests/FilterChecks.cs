using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SaveManager
{
    partial class Manager
    {
        void CheckLibraryFilters(Action<Button> checkHit, Action<FrameworkElement,string> snap)
        {
            void Check(bool ok,string reason)
            {
                if (!ok) throw new Exception(reason);
            }
            void Click(string name)
            {
                Window.UpdateLayout();
                var button = Btn(name);
                checkHit(button);
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
            var search = Get<TextBox>("Search");
            var oldGame = game;
            var oldWidth = Window.Width;
            var oldSort = sort;
            var oldTab = tab;
            var oldCategory = category;
            var oldLocations = showLocationDetails;
            Window.Width = Window.MinWidth;
            search.Text = "NoSuchGame_82765";
            Window.UpdateLayout();
            Check(!Btn("Launch").IsVisible && !Btn("Sync").IsVisible &&
                Btn("AddSearch").IsVisible && !Btn("ViewResult").IsVisible && game == oldGame,
                "A failed search must hide the previous game's actions.");
            snap(Window,"search-empty");
            Click("ResetSearch");
            Check(search.Text == "" && tab == oldTab && category == oldCategory && game == oldGame && Btn("Launch").IsVisible,
                "Search reset lost the original filters.");
            search.Text = games[1].Name;
            Check(Btn("ViewResult").IsVisible && !Btn("Launch").IsVisible && game == oldGame,
                "The previous game must stay hidden until a result is chosen.");
            Click("ViewResult");
            Check(game == games[1] && Btn("Launch").IsVisible, "Open first matching result");
            Click("ClearSearch");
            Select(oldGame);

            sort = SlotSort.Newest;
            category = 1;
            tab = 1;
            DrawCards();
            Window.UpdateLayout();
            Check(Btn("ClearFilters").IsVisible && !Btn("ResetFilter").IsVisible && tiles.Count > 0,
                "Missing filter reset for a populated result.");
            foreach (var button in Get<StackPanel>("Tabs").Children.OfType<Button>()) checkHit(button);
            foreach (var id in new[] { "UnlockGallery","Routes","Sort","Type" }) checkHit(Btn(id));
            snap(Window,"filters-narrow");
            Click("ClearFilters");
            Check(tab == 0 && category == 0 && sort == SlotSort.Newest && !Btn("ClearFilters").IsVisible,
                "Reset must clear both filters but preserve sort.");
            slots = new List<Slot>();
            book = new ManualPages { Size = 6, Columns = 3 };
            sort = SlotSort.Number;
            ShowLocations(false);
            DrawCards();
            Window.UpdateLayout();
            Check(pageGrid == null && Btn("CheckLocations").IsVisible && Get<StackPanel>("NoSlots").IsVisible,
                "An entirely empty library needs a useful next action.");
            Click("CheckLocations");
            Check(Get<Border>("LocationPanel").IsVisible && !Btn("CheckLocations").IsVisible, "Reveal locations");
            Window.Width = oldWidth;
            sort = oldSort;
            tab = oldTab;
            category = oldCategory;
            showLocationDetails = oldLocations;
            Select(oldGame);
            Window.UpdateLayout();
            Console.WriteLine("Search state, empty saves and clear filters in a narrow window passed.");
        }
    }
}
