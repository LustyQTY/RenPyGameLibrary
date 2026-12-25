using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;

namespace SaveManager
{
    partial class Manager
    {
        const string Ink = "Ink", Muted = "Muted", Accent = "Accent", Lilac = "Lilac", Line = "Line",
            Paper = "Paper", Warning = "Warning", Danger = "Danger", Success = "Success", Teal = "Teal",
            PrimaryFill = "PrimaryFill", OnPrimary = "OnPrimary", WarningFill = "WarningFill";

        // A detached menu can retain a resource after the application dictionary changes.
        // Keep each brush alive and change its color instead. The binding also prevents
        // WPF from freezing a shared brush when it is first used in a template.
        sealed class Swatch : DependencyObject
        {
            static readonly DependencyProperty ValueProperty =
                DependencyProperty.Register("Value",typeof(Color),typeof(Swatch));
            readonly Color light, dark;
            public readonly SolidColorBrush Brush = new SolidColorBrush();

            internal Swatch(string day, string night)
            {
                light = (Color)ColorConverter.ConvertFromString(day);
                dark = (Color)ColorConverter.ConvertFromString(night);
                SetDark(false);
                BindingOperations.SetBinding(Brush,SolidColorBrush.ColorProperty,
                    new Binding { Source = this, Path = new PropertyPath(ValueProperty), Mode = BindingMode.OneWay });
            }

            internal void SetDark(bool enabled) => SetValue(ValueProperty,enabled ? dark : light);
        }

        // Accent text and solid action buttons need different contrast on a dark surface.
        static Dictionary<string,Swatch> Palette()
        {
            var colors = new Dictionary<string,Swatch>();
            void Add(string name, string light, string night)
            {
                colors.Add(name,new Swatch(light,night));
            }
            Add("CanvasFill",    "#F5F6FA", "#13151D");
            Add("DialogFill",    "#F9FAFD", "#161822");
            Add(Paper,           "#FFFFFF", "#1D202C");
            Add("CardFill",      "#FFFFFF", "#202431");
            Add("FieldFill",     "#F6F7FA", "#151822");
            Add("Placeholder",   "#ECF0F7", "#151823");
            Add("PreviewMat",    "#151827", "#0D0F16");
            Add(Ink,             "#20263C", "#F1F2FA");
            Add("Secondary",     "#47516A", "#CFD4E6");
            Add("ButtonText",    "#323B54", "#E2E5F2");
            Add(Muted,           "#68728B", "#ADB5CB");
            Add("SubtleText",    "#788299", "#98A2BD");
            Add("SubduedIcon",   "#939CB1", "#929BB7");
            Add(Line,            "#E1E5EF", "#32384A");
            Add("FieldLine",     "#D5D9E7", "#41495F");
            Add("Divider",       "#EBEDF4", "#303545");
            Add("EmptyFill",     "#FCFCFF", "#191C27");
            Add("EmptyLine",     "#C4CADD", "#48526D");
            Add("EmptyIcon",     "#8088AF", "#919BC1");
            Add("ScrollThumb",   "#CDD1DE", "#444B60");
            Add("ScrollHover",   "#99A2BB", "#646E87");
            Add("ScrollPressed", "#868CA7", "#7E8AA8");
            Add(Accent,          "#554ADD", "#B0A6FF");
            Add(PrimaryFill,     "#554ADD", "#6556DD");
            Add(OnPrimary,       "#FFFFFF", "#FFFFFF");
            Add(Lilac,           "#EFEEFF", "#343052");
            Add("ActiveMuted",   "#625C9F", "#C2BDF3");
            Add("Focus",         "#8980EC", "#998DFF");
            Add("Hover",         "#105348C8", "#179A91FF");
            Add("Pressed",       "#240F103A", "#285046AB");
            Add("CardHover",     "#FCFBFF", "#282B3E");
            Add("TabHover",      "#F4F4FD", "#292B42");
            Add("DropTint",      "#11554ADD", "#308D80FF");
            Add("DropFill",      "#EDEBFF", "#343053");
            Add("PageHover",     "#DFDBFF", "#4A4277");
            Add("StatusText",    "#59688A", "#ADB9D8");
            Add("NeutralFill",   "#EEF1F7", "#303749");
            Add(Success,         "#08765C", "#76DEB9");
            Add("SyncText",      "#357568", "#79D3B7");
            Add("SuccessFill",   "#DFF6EE", "#1B403A");
            Add(Teal,            "#08786D", "#74DCD6");
            Add("TealFill",      "#E0F6F1", "#193E43");
            Add(Warning,         "#A4490A", "#FFBD79");
            Add(WarningFill,     "#FFECD8", "#4C3327");
            Add(Danger,          "#B32D41", "#FF98A9");
            Add("DangerFill",    "#FCE3E8", "#4D2634");
            Add("DeleteFill",    "#BC344B", "#C23753");
            Add("ToastFill",     "#292E48", "#3B425B");
            Add("TipFill",       "#F72A3047", "#FC363D55");
            Add("GhostFill",     "#EE292E48", "#F1404663");
            Add("GhostHint",     "#DFDFFF", "#E4E1FF");
            Add("Scrim",         "#B9F6F7FB", "#C411131D");
            return colors;
        }

        static readonly Dictionary<string,Swatch> palette = Palette();
        static SolidColorBrush Paint(string name) => palette[name].Brush;

        static bool isDark;
        Func<bool> systemUsesDark = WindowsUsesDark;
        static bool WindowsUsesDark()
        {
            try
            {
                const string path = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
                return Registry.GetValue(path,"AppsUseLightTheme",1) is int value && value == 0;
            }
            catch (Exception e) when (e is UnauthorizedAccessException || e is System.Security.SecurityException ||
                e is System.IO.IOException || e is PlatformNotSupportedException) { return false; }
        }

        void SetTheme(string mode)
        {
            if (mode == prefs.Theme) return;
            prefs.Theme = mode;
            RefreshTheme();
            Remember();
        }

        void RefreshTheme()
        {
            bool dark = prefs.Theme == "Dark" || (prefs.Theme == "System" && systemUsesDark());
            if (dark == isDark) return;
            isDark = dark;
            foreach (var color in palette.Values) color.SetDark(dark);
            foreach (Window window in Application.Current.Windows) ApplyTitleBar(window);
        }

        void InitializeTheme()
        {
            if (Application.Current.Resources[Ink] != Paint(Ink))
            {
                var resources = new ResourceDictionary();
                foreach (var entry in palette) resources.Add(entry.Key,entry.Value.Brush);
                Application.Current.Resources.MergedDictionaries.Add(resources);
            }
            RefreshTheme();
            Window.SourceInitialized += (_,__) => {
                ApplyTitleBar(Window);
                var source = (HwndSource)PresentationSource.FromVisual(Window);
                source.AddHook(ThemeHook);
            };
            // Also catch a missed broadcast after sleep or a session change.
            Window.Activated += (_,__) => { if (prefs.Theme == "System") RefreshTheme(); };
        }

        IntPtr ThemeHook(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_SETTINGCHANGE = 0x001A, WM_THEMECHANGED = 0x031A;
            if ((message == WM_SETTINGCHANGE || message == WM_THEMECHANGED) && prefs.Theme == "System")
                Window.Dispatcher.BeginInvoke(new Action(RefreshTheme));
            return IntPtr.Zero;
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

        void ApplyTitleBar(Window window)
        {
            // Native title bars are optional. Older Windows builds ignore unsupported attributes.
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            int dark = isDark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(handle,20,ref dark,sizeof(int)) != 0)
                    DwmSetWindowAttribute(handle,19,ref dark,sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }
    }
}
