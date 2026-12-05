using System;
using System.Collections.Generic;
using System.Globalization;

namespace CtrlDesk
{
    public sealed class WorkPattern
    {
        public int Days { get; set; }
        public string Start { get; set; }
        public string End { get; set; }
        public string LunchStart { get; set; }
        public string LunchEnd { get; set; }
        public Dictionary<string, bool> Dates { get; set; }

        public WorkPattern()
        {
            Days = 62; // Monday through Friday, with Sunday at bit zero.
            Start = "08:30";
            End = "17:30";
            LunchStart = "12:00";
            LunchEnd = "13:00";
        }

        internal WorkPattern Copy()
        {
            var result = (WorkPattern)MemberwiseClone();
            result.Dates = new Dictionary<string, bool>(Dates ?? new Dictionary<string, bool>());
            return result;
        }

        internal bool Works(DateTime day)
        {
            bool works;
            return Dates != null && Dates.TryGetValue(PlannerStore.DayKey(day), out works)
                ? works : (Days & (1 << (int)day.DayOfWeek)) != 0;
        }

        internal string Periods(out TimeSpan start, out TimeSpan end, out TimeSpan lunch, out TimeSpan back)
        {
            lunch = back = TimeSpan.Zero;
            bool opens = Clock(Start, out start), closes = Clock(End, out end);
            if (!opens || !closes || start >= end) return "근무 시작과 종료를 같은 날의 시각으로 입력하세요.";
            if (String.IsNullOrWhiteSpace(LunchStart) && String.IsNullOrWhiteSpace(LunchEnd)) return null;
            if (!Clock(LunchStart, out lunch) || !Clock(LunchEnd, out back) || lunch >= back || lunch < start || back > end)
                return "점심 시작·종료를 근무시간 안에 입력하거나 두 칸을 모두 비우세요.";
            return null;
        }

        private static bool Clock(string text, out TimeSpan value)
        {
            return TimeSpan.TryParseExact((text ?? "").Trim(), new[] { @"h\:mm", @"hh\:mm" },
                CultureInfo.InvariantCulture, out value) && value < TimeSpan.FromDays(1);
        }
    }

    internal static class WorkingHours
    {
        internal sealed class Period
        {
            internal DateTime Start, End;
        }

        // All output is in the desktop calendar's clock. Office hours and exceptions belong to the workplace date.
        internal static IEnumerable<Period> Between(DesktopSize settings, DateTime from, DateTime until, TimeZoneInfo pc)
        {
            if (from >= until) yield break;
            settings = settings ?? new DesktopSize();
            pc = pc ?? TimeZoneInfo.Local;
            bool configured = settings.HomeHours != null || settings.TravelHours != null;
            var home = configured ? WeatherCity.Find(settings.HomeCity) : null;
            DateTime switchAt = from;
            if (configured && settings.WeatherMode == "trip")
            {
                var city = WeatherCity.Find(settings.TravelCity);
                DateTime last = DateTime.MaxValue;
                if (city != null && (String.IsNullOrEmpty(settings.TravelUntil) ||
                    DateTime.TryParseExact(settings.TravelUntil, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out last)))
                {
                    switchAt = last.Date == DateTime.MaxValue.Date ? until : AtDesktop(last.Date.AddDays(1), city, pc);
                    foreach (var period in ForPlace(settings.TravelHours, city, pc, from, Earlier(switchAt, until))) yield return period;
                }
            }
            foreach (var period in ForPlace(settings.HomeHours, home, pc, Later(switchAt, from), until)) yield return period;
        }

        internal static IEnumerable<Period> ForPlace(WorkPattern pattern, WeatherCity city, TimeZoneInfo pc, DateTime from, DateTime until, bool? vietnamHolidays = null)
        {
            if (from >= until) yield break;
            pattern = pattern ?? new WorkPattern();
            TimeSpan opens, closes, lunch, back;
            if (pattern.Periods(out opens, out closes, out lunch, out back) != null) yield break;
            var last = AtPlace(until, city, pc).Date;
            for (var day = AtPlace(from, city, pc).Date; day <= last; day = day.AddDays(1))
            {
                if (!pattern.Works(day)) continue;
                if (vietnamHolidays.HasValue && (pattern.Dates == null || !pattern.Dates.ContainsKey(PlannerStore.DayKey(day))) &&
                    CalendarHolidays.Name(day, vietnamHolidays.Value).Length > 0) continue;
                var first = new Period { Start = Later(from, AtDesktop(day + opens, city, pc)),
                    End = Earlier(until, AtDesktop(day + (back > lunch ? lunch : closes), city, pc)) };
                if (first.Start < first.End) yield return first;
                if (back <= lunch) continue;
                var second = new Period { Start = Later(from, AtDesktop(day + back, city, pc)), End = Earlier(until, AtDesktop(day + closes, city, pc)) };
                if (second.Start < second.End) yield return second;
            }
        }

        private static DateTime AtPlace(DateTime desktop, WeatherCity city, TimeZoneInfo pc)
        {
            if (city == null) return desktop;
            var wall = DateTime.SpecifyKind(desktop, DateTimeKind.Unspecified);
            // Calendar bounds can fall in a skipped hour when the Windows clock changes.
            while (pc.IsInvalidTime(wall)) wall = wall.AddMinutes(1);
            return city.Local(new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(wall, pc)));
        }

        private static DateTime AtDesktop(DateTime local, WeatherCity city, TimeZoneInfo pc)
        {
            return city == null ? local : TimeZoneInfo.ConvertTimeFromUtc(city.InstantAt(local).UtcDateTime, pc);
        }

        private static DateTime Earlier(DateTime a, DateTime b) { return a < b ? a : b; }
        private static DateTime Later(DateTime a, DateTime b) { return a > b ? a : b; }
    }
}
