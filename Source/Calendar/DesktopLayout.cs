using System;
using System.Windows;

namespace WorkCalendar
{
    internal static class DesktopLayout
    {
        internal const int Inset = 8;
        internal const int Divider = 10;
        internal const int EdgeGrip = 10;
        internal const int DefaultTaskWidth = 240;

        internal static double MaxWidth(Rect work) { return Math.Max(1, work.Width - Inset * 2); }
        internal static double MaxHeight(Rect work) { return Math.Max(1, work.Height - Inset * 2); }
        internal static double MinWidth(Rect work) { return Math.Min(760, MaxWidth(work)); }
        internal static double MinHeight(Rect work) { return Math.Min(500, MaxHeight(work)); }

        // Which edges stay put when the size changes: a moved calendar keeps its top-left corner.
        internal static bool AnchoredLeft(DesktopSize size) { return size.FreePosition || AtLeft(size.Position); }
        internal static bool AnchoredBottom(DesktopSize size) { return !size.FreePosition && AtBottom(size.Position); }

        internal static bool AtLeft(DashboardPosition position)
        {
            return position == DashboardPosition.TopLeft || position == DashboardPosition.BottomLeft;
        }

        internal static bool AtBottom(DashboardPosition position)
        {
            return position == DashboardPosition.BottomLeft || position == DashboardPosition.BottomRight;
        }

        internal static Rect Dashboard(Rect work, DesktopSize size)
        {
            var maxWidth = MaxWidth(work);
            var maxHeight = MaxHeight(work);
            var leftSpace = Math.Min(224, work.Width * .115);
            var defaultWidth = maxWidth - leftSpace;
            var width = Clamp(size.Width > 0 ? size.Width : defaultWidth, MinWidth(work), maxWidth);
            var height = Clamp(size.Height > 0 ? size.Height : maxHeight, MinHeight(work), maxHeight);
            if (size.MiniMode) { width=Math.Min(380,maxWidth); height=Math.Min(104,maxHeight); }
            var left = AtLeft(size.Position) ? work.Left + Inset : work.Right - Inset - width;
            var top = AtBottom(size.Position) ? work.Bottom - Inset - height : work.Top + Inset;
            if (size.FreePosition)
            {
                // Dragged by its move handle: keep it where it was put, but always fully on that monitor.
                left = Clamp(work.Left + size.Left, work.Left, work.Right - width);
                top = Clamp(work.Top + size.Top, work.Top, work.Bottom - height);
            }
            return new Rect(left, top, width, height);
        }

        internal static double TaskWidth(double dashboardWidth, double requested)
        {
            var preferred = requested > 0 ? requested : DefaultTaskWidth;
            return Clamp(preferred, MinTaskWidth(dashboardWidth), MaxTaskWidth(dashboardWidth));
        }

        internal static double MaxTaskWidth(double dashboardWidth)
        {
            return Math.Min(360, Math.Max(1, dashboardWidth - EdgeGrip - Divider - 350));
        }

        internal static double MinTaskWidth(double dashboardWidth)
        {
            return Math.Min(160, MaxTaskWidth(dashboardWidth));
        }

        internal static Rect Search(Rect work, DesktopSize size, double preferredHeight = 526)
        {
            var dashboard = Dashboard(work, size);
            var width = Math.Min(430, MaxWidth(work));
            var left = Clamp(dashboard.Left + Inset, work.Left + Inset, work.Right - Inset - width);
            var height = Math.Max(1, Math.Min(preferredHeight, work.Height - Inset * 2));
            return new Rect(left, Math.Min(dashboard.Top, work.Bottom - Inset - height), width, height);
        }

        private static double Clamp(double value, double lower, double upper)
        {
            return Math.Max(lower, Math.Min(upper, value));
        }
    }
}
