using System;
using System.Globalization;

namespace WorkCalendar
{
    // Korean lunar dates and the 24 solar terms for each calendar cell, so the old lunar desktop calendar is no longer needed.
    internal static class LunarCalendar
    {
        private static readonly KoreanLunisolarCalendar Korean = new KoreanLunisolarCalendar();
        // Solar terms in order of the sun's apparent longitude, starting at 0° (춘분) and stepping 15°.
        private static readonly string[] Terms =
        {
            "춘분", "청명", "곡우", "입하", "소만", "망종", "하지", "소서", "대서", "입추", "처서", "백로",
            "추분", "한로", "상강", "입동", "소설", "대설", "동지", "소한", "대한", "입춘", "우수", "경칩"
        };
        private static readonly TimeSpan Korea = TimeSpan.FromHours(9);

        // "10.22", or "윤4.3" in a leap month; empty outside the supported range (918–2050).
        internal static string Date(DateTime day)
        {
            int month, date;
            bool leap;
            if (!Convert(day, out month, out date, out leap)) return "";
            return (leap ? "윤" : "") + month.ToString(CultureInfo.InvariantCulture) + "." + date.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool Convert(DateTime day, out int month, out int date, out bool leap)
        {
            month = date = 0;
            leap = false;
            var value = day.Date;
            if (value < Korean.MinSupportedDateTime || value > Korean.MaxSupportedDateTime) return false;
            var year = Korean.GetYear(value);
            var raw = Korean.GetMonth(value);
            var leapMonth = Korean.GetLeapMonth(year);
            // GetMonth counts the leap month as its own month: with 윤4월 the months run 1,2,3,4,윤4(=5),5(=6)…
            leap = leapMonth > 0 && raw == leapMonth;
            month = leapMonth > 0 && raw >= leapMonth ? raw - 1 : raw;
            date = Korean.GetDayOfMonth(value);
            return true;
        }

        // The solar term whose moment falls on this day in Korean time, or empty.
        internal static string SolarTerm(DateTime day)
        {
            // The cell's date is a Korean calendar day whatever this PC's own time zone is.
            var start = new DateTimeOffset(DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified), Korea);
            var before = Longitude(start);
            var after = Longitude(start.AddDays(1));
            var first = (int)Math.Floor(before / 15);
            var next = (int)Math.Floor((after < before ? after + 360 : after) / 15);
            if (next == first) return "";
            return Terms[next % 24];
        }

        // Apparent ecliptic longitude of the sun in degrees (Meeus, low accuracy, about 0.01°).
        internal static double Longitude(DateTimeOffset moment)
        {
            // Terrestrial time runs about 69 s ahead of UTC.
            var julian = moment.UtcDateTime.ToOADate() + 2415018.5 + 69.0 / 86400;
            var t = (julian - 2451545.0) / 36525;
            var mean = 280.46646 + 36000.76983 * t + 0.0003032 * t * t;
            var anomaly = Radians(357.52911 + 35999.05029 * t - 0.0001537 * t * t);
            var centre = (1.914602 - 0.004817 * t - 0.000014 * t * t) * Math.Sin(anomaly) +
                (0.019993 - 0.000101 * t) * Math.Sin(2 * anomaly) + 0.000289 * Math.Sin(3 * anomaly);
            var node = Radians(125.04 - 1934.136 * t);
            var apparent = mean + centre - 0.00569 - 0.00478 * Math.Sin(node);
            apparent %= 360;
            return apparent < 0 ? apparent + 360 : apparent;
        }

        private static double Radians(double degrees) { return degrees * Math.PI / 180; }
    }
}
