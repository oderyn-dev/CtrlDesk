using System;
using System.IO;

namespace CtrlDesk
{
    public enum DashboardPosition { TopRight, BottomRight, TopLeft, BottomLeft }

    public sealed class DesktopSize
    {
        internal const int DefaultTransparency = 8;
        internal const int DefaultTextSize = 12;
        internal const int MaximumTransparency = 90;
        internal const int MinimumTextSize = 11;
        internal const int MaximumTextSize = 18;

        public DesktopSize()
        {
            BackgroundTransparency = DefaultTransparency;
            EventTextSize = DefaultTextSize;
            WeeksBefore = WeeksAfter = 2;
            WeekView = true;
            KoreanHolidays = VietnamHolidays = true;
            ShowConversion = true;
            KoreaClosing = "18:00";
            ShowLunar = true;
        }

        public double Width { get; set; }
        public double Height { get; set; }
        public double TasksWidth { get; set; }
        public int BackgroundTransparency { get; set; }
        public int EventTextSize { get; set; }
        public DashboardPosition Position { get; set; }
        public bool WeekView { get; set; }
        public string DetailView { get; set; }
        public int WeeksBefore { get; set; }
        public int WeeksAfter { get; set; }
        public bool KoreanHolidays { get; set; }
        public bool VietnamHolidays { get; set; }
        public bool CurrencyFromWon { get; set; }
        public bool ShowConversion { get; set; }
        public string KoreaClosing { get; set; }
        // Small lunar date and solar term in each date cell.
        public bool ShowLunar { get; set; }
        // Keep archived files in one folder per ISO week instead of one per day.
        public bool FolderByWeek { get; set; }
        public bool LinkArchive { get; set; }
        // Opaque panels so the wallpaper and other desktop programs do not show through the text.
        public bool ReadingMode { get; set; }
        public bool MiniMode { get; set; }
        public CalendarAudience Audience { get; set; }
        public string WeatherMode { get; set; }
        public string HomeCity { get; set; }
        public string TravelCity { get; set; }
        public string TravelUntil { get; set; }
        public WorkPattern HomeHours { get; set; }
        public WorkPattern TravelHours { get; set; }

        // Monitor device name such as \\.\DISPLAY2; empty means the primary monitor.
        public string Monitor { get; set; }
        // When true the calendar sits at Left/Top (DIPs from the monitor's work area) instead of a corner.
        public bool FreePosition { get; set; }
        public double Left { get; set; }
        public double Top { get; set; }

        internal int EffectiveTransparency { get { return ReadingMode ? 0 : BackgroundTransparency; } }

        internal DesktopSize Copy() { return (DesktopSize)MemberwiseClone(); }
    }

    internal sealed class DesktopPreferences
    {
        private readonly string path;
        internal event EventHandler Changed;
        internal DesktopSize Size { get; private set; }

        internal DesktopPreferences(string path)
        {
            this.path = path;
            Size = new DesktopSize();
            try
            {
                if (File.Exists(path))
                {
                    var json = File.ReadAllText(path);
                    var fields = CloudJson.Read<System.Collections.Generic.Dictionary<string, object>>(json);
                    Size = CloudJson.Read<DesktopSize>(json) ?? Size;
                    // Settings saved before these options existed used the monthly grid and weekly archive.
                    if (fields != null && !fields.ContainsKey("WeekView")) Size.WeekView = false;
                    if (fields != null && !fields.ContainsKey("FolderByWeek")) Size.FolderByWeek = true;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidOperationException) { }
            catch (ArgumentException) { }
            Clean(Size);
        }

        internal void Resize(double width, double height, double taskWidth)
        {
            var next = Size.Copy();
            next.Width = width;
            next.Height = height;
            next.TasksWidth = taskWidth;
            Apply(next);
        }

        internal void Apply(DesktopSize next)
        {
            Clean(next);
            if (Size.Width == next.Width && Size.Height == next.Height && Size.TasksWidth == next.TasksWidth &&
                Size.BackgroundTransparency == next.BackgroundTransparency && Size.EventTextSize == next.EventTextSize &&
                Size.Position == next.Position && Size.WeekView == next.WeekView && Size.DetailView == next.DetailView && Size.WeeksBefore == next.WeeksBefore &&
                Size.WeeksAfter == next.WeeksAfter && Size.KoreanHolidays == next.KoreanHolidays && Size.VietnamHolidays == next.VietnamHolidays &&
                Size.CurrencyFromWon == next.CurrencyFromWon && Size.ShowConversion == next.ShowConversion && Size.KoreaClosing == next.KoreaClosing &&
                Size.ShowLunar == next.ShowLunar && Size.FolderByWeek == next.FolderByWeek && Size.LinkArchive == next.LinkArchive && Size.ReadingMode == next.ReadingMode && Size.MiniMode == next.MiniMode &&
                Size.WeatherMode==next.WeatherMode && Size.HomeCity==next.HomeCity && Size.TravelCity==next.TravelCity && Size.TravelUntil==next.TravelUntil &&
                Size.HomeHours == next.HomeHours && Size.TravelHours == next.TravelHours &&
                Size.Audience == next.Audience && Size.Monitor == next.Monitor && Size.FreePosition == next.FreePosition && Size.Left == next.Left && Size.Top == next.Top)
                return;
            Size = next;
            var changed = Changed;
            if (changed != null) changed(this, EventArgs.Empty);
        }

        internal bool SaveWorkHours(WorkPattern home, WorkPattern trip)
        {
            var next = Size.Copy();
            next.HomeHours = home.Copy();
            next.TravelHours = trip.Copy();
            try { LocalFile.Write(path, next); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            Apply(next);
            return true;
        }

        internal bool Save()
        {
            try { LocalFile.Write(path, Size); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal bool Reset()
        {
            Apply(new DesktopSize());
            return Save();
        }

        private static void Clean(DesktopSize size)
        {
            if(!Enum.IsDefined(typeof(CalendarAudience),size.Audience)) size.Audience=CalendarAudience.All;
            size.Width = CleanDimension(size.Width);
            if (size.DetailView != "주" && size.DetailView != "일" && size.DetailView != "목록") size.DetailView = null;
            size.Height = CleanDimension(size.Height);
            size.WeeksBefore = Math.Max(0, Math.Min(3, size.WeeksBefore));
            size.WeeksAfter = Math.Max(0, Math.Min(3, size.WeeksAfter));
            size.TasksWidth = CleanDimension(size.TasksWidth);
            size.BackgroundTransparency = Math.Max(0, Math.Min(DesktopSize.MaximumTransparency, size.BackgroundTransparency));
            size.EventTextSize = Math.Max(DesktopSize.MinimumTextSize, Math.Min(DesktopSize.MaximumTextSize, size.EventTextSize));
            TimeSpan closing;
            if(!TimeSpan.TryParseExact(size.KoreaClosing,@"hh\:mm",System.Globalization.CultureInfo.InvariantCulture,out closing) ||
                closing>=TimeSpan.FromDays(1)) size.KoreaClosing="18:00";
            if (!Enum.IsDefined(typeof(DashboardPosition), size.Position)) size.Position = DashboardPosition.TopRight;
            size.Monitor = size.Monitor ?? "";
            if (Double.IsNaN(size.Left) || Double.IsInfinity(size.Left)) size.Left = 0;
            if (Double.IsNaN(size.Top) || Double.IsInfinity(size.Top)) size.Top = 0;
        }

        private static double CleanDimension(double value)
        {
            return value > 0 && !Double.IsInfinity(value) ? value : 0;
        }
    }
}
