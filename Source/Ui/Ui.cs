using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;

namespace WorkCalendar
{
    internal static class Ui
    {
        internal static readonly Brush Panel = PanelAt(DesktopSize.DefaultTransparency);
        internal static readonly Brush CalendarCell = ColorBrush(14, 96, 123, 147);
        internal static readonly Brush CalendarOffMonth = ColorBrush(27, 6, 13, 25);
        internal static readonly Brush CalendarAdjacentMonth = ColorBrush(54, 92, 116, 163);
        internal static readonly Brush CalendarMonthEdge = ColorBrush(199, 145, 174, 222);
        internal static readonly Brush CalendarMonthLabel = ColorBrush(235, 54, 76, 108);
        internal static readonly Brush CalendarCurrentWeek = ColorBrush(62, 107, 192, 170);
        internal static readonly Brush CalendarGrid = ColorBrush(184, 70, 82, 82);
        internal static readonly Brush WeekGutter = ColorBrush(88, 10, 23, 38);
        internal static readonly Brush Sunday = ColorBrush(255, 249, 168, 159);
        internal static readonly Brush CalendarSelected = ColorBrush(88, 44, 83, 88);
        internal static readonly Brush CalendarEvent = ColorBrush(205, 41, 59, 79);
        internal static readonly Brush ResizeTrack = ColorBrush(15, 176, 201, 233);
        internal static readonly Brush Surface = ColorBrush(255, 29, 34, 37);
        internal static readonly Brush Line = ColorBrush(255, 64, 77, 78);
        internal static readonly Brush Raised = ColorBrush(255, 43, 52, 55);
        internal static readonly Brush Hover = ColorBrush(255, 55, 68, 71);
        internal static readonly Brush Ink = ColorBrush(255, 239, 246, 254);
        internal static readonly Brush Dim = ColorBrush(255, 179, 194, 214);
        internal static readonly Brush Faint = ColorBrush(255, 123, 147, 175);
        internal static readonly Brush Accent = ColorBrush(255, 151, 232, 209);
        internal static readonly Brush AccentHover = ColorBrush(255, 191, 250, 233);
        internal static readonly Brush AccentInk = ColorBrush(255, 19, 55, 54);
        internal static readonly Brush CloudAccent = ColorBrush(255, 174, 203, 249);
        internal static readonly Brush MeetingAccent = ColorBrush(255, 140, 199, 255);
        internal static readonly Brush NextWeekAccent = ColorBrush(255, 255, 204, 128);
        internal static readonly Brush FolderAccent = ColorBrush(255, 207, 188, 253);
        internal static readonly Brush DropHighlight = ColorBrush(232, 38, 91, 82);
        internal static readonly Brush Warning = ColorBrush(255, 255, 178, 158);

        internal static Brush CategoryAccent(WorkCategory category)
        {
            if (category == WorkCategory.Meeting) return MeetingAccent;
            if (category == WorkCategory.NextWeekTask) return NextWeekAccent;
            return Accent;
        }
        // Colours a person can give an entry from its right-click menu; keys are what planner.json stores.
        internal static readonly string[] EntryColorKeys = { "red", "orange", "yellow", "green", "mint", "blue", "purple", "pink", "gray" };
        internal static readonly string[] EntryColorNames = { "빨강", "주황", "노랑", "초록", "민트", "파랑", "보라", "분홍", "회색" };
        private static readonly Brush[] EntryColors =
        {
            ColorBrush(255, 255, 138, 128), ColorBrush(255, 255, 183, 107), ColorBrush(255, 242, 220, 104), ColorBrush(255, 140, 220, 140),
            ColorBrush(255, 151, 232, 209), ColorBrush(255, 130, 190, 255), ColorBrush(255, 200, 170, 255), ColorBrush(255, 249, 160, 210),
            ColorBrush(255, 170, 182, 198)
        };
        internal static Brush EntryColor(string key)
        {
            var index = Array.IndexOf(EntryColorKeys, key);
            return index < 0 ? null : EntryColors[index];
        }

        internal static Brush ActivityAccent(DesignActivity activity, Brush fallback)
        {
            switch (activity)
            {
                case DesignActivity.CustomerMeeting: return MeetingAccent;
                case DesignActivity.Drawing: return FolderAccent;
                case DesignActivity.Approval: return CloudAccent;
                case DesignActivity.Purchase: return NextWeekAccent;
                case DesignActivity.PanelBuild: return Sunday;
                case DesignActivity.Commission: return Accent;
                case DesignActivity.Family: return FolderAccent;
                case DesignActivity.Social: return CloudAccent;
                default: return fallback;
            }
        }
        internal static readonly FontFamily Typeface = new FontFamily("Malgun Gothic");
        internal const double MinimumText = 11;
        private static readonly FontFamily IconTypeface = new FontFamily("Segoe MDL2 Assets");
        private static readonly Style ButtonStyle = MakeButtonStyle();
        private static readonly Style MenuActionStyle = MakeMenuActionStyle();
        private static readonly ControlTemplate MenuTemplate = MakeMenuTemplate();

        private static Brush ColorBrush(byte alpha, byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
            brush.Freeze();
            return brush;
        }

        internal static Brush PanelAt(int transparency)
        {
            return ColorBrush((byte)System.Math.Round(255 * (100 - transparency) / 100.0), 27, 33, 36);
        }

        internal static void UseSoftwareRendering(Window window)
        {
            window.SourceInitialized += delegate
            {
                var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
                if (source != null) source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
            };
        }

        internal static TextBlock Text(string text, double size, Brush color, bool bold = false)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = Typeface,
                // Nothing smaller than 11 px: the dark, see-through panels make tiny type hard to read.
                FontSize = System.Math.Max(MinimumText, size),
                Foreground = color,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        internal static Button Button(string text, RoutedEventHandler click, Brush background = null, Brush foreground = null)
        {
            var button = new Button
            {
                Style = ButtonStyle,
                Content = text,
                Background = background ?? Brushes.Transparent,
                Foreground = foreground ?? Ink
            };
            if (click != null) button.Click += click;
            return button;
        }

        internal static TextBlock Icon(string glyph, double size, Brush color)
        {
            var icon = Text(glyph, size, color);
            icon.FontFamily = IconTypeface;
            return icon;
        }

        internal static Style SelectableListRowStyle()
        {
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(11, 7, 11, 8)));
            style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0, 0, 0, 4)));
            var chrome = new FrameworkElementFactory(typeof(Border), "Result");
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            chrome.SetValue(Border.BackgroundProperty, Ui.Raised);
            chrome.SetValue(Border.BorderThicknessProperty, new Thickness(2, 0, 0, 0));
            chrome.SetBinding(Border.PaddingProperty, Ui.FromParent("Padding"));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            chrome.AppendChild(presenter);
            var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = chrome };
            var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Border.BackgroundProperty, Ui.Hover, "Result"));
            selected.Setters.Add(new Setter(Border.BorderBrushProperty, Ui.Accent, "Result"));
            template.Triggers.Add(selected);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        internal static Button IconButton(string glyph, string label, RoutedEventHandler click)
        {
            var button = Button("", click, null, Dim);
            button.Content = Icon(glyph, 14, Dim);
            button.Width = 32;
            button.Height = 32;
            button.Padding = new Thickness(0);
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
            return button;
        }

        internal static ContextMenu Menu()
        {
            return new ContextMenu { Background = Surface, BorderBrush = Line, BorderThickness = new Thickness(1),
                Padding = new Thickness(4), FontFamily = Typeface, Template = MenuTemplate };
        }

        internal static MenuItem MenuAction(string title, RoutedEventHandler click)
        {
            var item = new MenuItem { Header = title, Style = MenuActionStyle };
            if (click != null) item.Click += click;
            return item;
        }

        private static Style MakeMenuActionStyle()
        {
            var style = new Style(typeof(MenuItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Ink));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
            var frame = new FrameworkElementFactory(typeof(Border), "MenuActionFrame");
            frame.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            frame.SetValue(Border.PaddingProperty, new Thickness(11, 6, 11, 6));
            var text = new FrameworkElementFactory(typeof(ContentPresenter));
            text.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            frame.AppendChild(text);
            var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = frame };
            var focus = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BackgroundProperty, Hover, "MenuActionFrame"));
            template.Triggers.Add(focus);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static ControlTemplate MakeMenuTemplate()
        {
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            frame.SetBinding(Border.BackgroundProperty, FromParent("Background"));
            frame.SetBinding(Border.BorderBrushProperty, FromParent("BorderBrush"));
            frame.SetBinding(Border.BorderThicknessProperty, FromParent("BorderThickness"));
            frame.SetBinding(Border.PaddingProperty, FromParent("Padding"));
            frame.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            return new ControlTemplate(typeof(ContextMenu)) { VisualTree = frame };
        }

        private static Style MakeButtonStyle()
        {
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.FontFamilyProperty, Typeface));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 5, 10, 6)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand));

            var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            chrome.SetBinding(Border.BackgroundProperty, FromParent("Background"));
            chrome.SetBinding(Border.PaddingProperty, FromParent("Padding"));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetBinding(FrameworkElement.HorizontalAlignmentProperty, FromParent("HorizontalContentAlignment"));
            content.SetBinding(FrameworkElement.VerticalAlignmentProperty, FromParent("VerticalContentAlignment"));
            content.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            chrome.AppendChild(content);

            var template = new ControlTemplate(typeof(Button)) { VisualTree = chrome };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, Hover, "Chrome"));
            template.Triggers.Add(hover);
            var accentHover = new MultiTrigger();
            accentHover.Conditions.Add(new Condition(UIElement.IsMouseOverProperty, true));
            accentHover.Conditions.Add(new Condition(Control.BackgroundProperty, Accent));
            accentHover.Setters.Add(new Setter(Border.BackgroundProperty, AccentHover, "Chrome"));
            template.Triggers.Add(accentHover);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Chrome"));
            focus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "Chrome"));
            template.Triggers.Add(focus);

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        internal static Binding FromParent(string property)
        {
            return new Binding(property) { RelativeSource = RelativeSource.TemplatedParent };
        }
    }
}
