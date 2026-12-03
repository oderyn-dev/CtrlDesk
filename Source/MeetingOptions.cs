using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WorkCalendar
{
    // The date under the pointer is the first Bac Ninh date shown in the picker.
    // Store choices as instants so changing Windows time zone cannot move a copied meeting.
    internal static class MeetingOptions
    {
        internal const int Days = 7;
        internal static readonly TimeSpan Duration = TimeSpan.FromMinutes(30);
        internal static readonly WeatherCity Vietnam = WeatherCity.Find("1591449");
        internal static readonly WeatherCity Korea = WeatherCity.Find("1835848");
        private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");

        private static WorkPattern Pattern(DesktopSize settings, WeatherCity office)
        {
            var home = WeatherCity.Find(settings.HomeCity);
            var trip = WeatherCity.Find(settings.TravelCity);
            if (home != null && home.Country == office.Country && settings.HomeHours != null) return settings.HomeHours;
            if (trip != null && trip.Country == office.Country && settings.TravelHours != null) return settings.TravelHours;
            return new WorkPattern();
        }

        private static DateTime WallToUtc(DateTime wall, TimeZoneInfo pc, bool end)
        {
            wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            while (pc.IsInvalidTime(wall)) wall = wall.AddMinutes(1);
            if (pc.IsAmbiguousTime(wall))
            {
                var offsets = pc.GetAmbiguousTimeOffsets(wall);
                return new DateTimeOffset(wall, end ? offsets.Min() : offsets.Max()).UtcDateTime;
            }
            return TimeZoneInfo.ConvertTimeToUtc(wall, pc);
        }

        private static bool Blocks(CalendarEntry entry)
        {
            return CalendarVisibility.ReservesTime(entry) || (entry != null && entry.AllDay && !entry.IsTask &&
                !entry.WeekOnly && !entry.ShowAsFree && entry.Category != WorkCategory.Note &&
                (entry.SourcePrivate || CalendarVisibility.Personal(entry.Activity) || entry.Category == WorkCategory.Schedule || entry.Category == WorkCategory.Meeting));
        }

        private static WorkingHours.Period Busy(CalendarEntry entry, TimeZoneInfo pc)
        {
            var start = entry.StartUtc ?? WallToUtc(entry.Start, pc, false);
            var end = entry.EndUtc ?? WallToUtc(entry.End, pc, true);
            if (end <= start) end = entry.AllDay ? WallToUtc(entry.Start.Date.AddDays(1), pc, true) : start.AddHours(1);
            return new WorkingHours.Period { Start = start, End = end };
        }

        internal static DateTime[] Find(DateTime firstDate, DateTimeOffset now, DesktopSize settings, TimeZoneInfo pc,
            IEnumerable<CalendarEntry> appointments)
        {
            var rangeStart = Vietnam.InstantAt(firstDate.Date).UtcDateTime;
            var from = now.UtcDateTime > rangeStart ? now.UtcDateTime : rangeStart;
            var until = Vietnam.InstantAt(firstDate.Date.AddDays(Days)).UtcDateTime;
            if (from >= until) return new DateTime[0];
            var vn = WorkingHours.ForPlace(Pattern(settings, Vietnam), Vietnam, TimeZoneInfo.Utc, from, until, true);
            var kr = WorkingHours.ForPlace(Pattern(settings, Korea), Korea, TimeZoneInfo.Utc, from, until, false).ToArray();
            var busy = appointments.Where(Blocks).Select(e => Busy(e, pc))
                .Where(b => b.End > from && b.Start < until).OrderBy(b => b.Start).ToArray();
            var result = new List<DateTime>();
            int blocked = 0;
            foreach (var local in vn)
            foreach (var partner in kr)
            {
                var start = FreeTime.RoundUp(local.Start > partner.Start ? local.Start : partner.Start);
                var end = local.End < partner.End ? local.End : partner.End;
                for (var slot = start; slot + Duration <= end; slot += Duration)
                {
                    while (blocked < busy.Length && busy[blocked].End <= slot) blocked++;
                    if (blocked == busy.Length || busy[blocked].Start >= slot + Duration)
                        result.Add(DateTime.SpecifyKind(slot, DateTimeKind.Utc));
                }
            }
            return result.ToArray();
        }

        internal static string DateLabel(DateTime utc)
        { return Vietnam.Local(new DateTimeOffset(utc)).ToString("M월 d일 (ddd)", Korean); }

        internal static string Clock(DateTime utc, WeatherCity city)
        {
            var wall = city.Local(new DateTimeOffset(utc));
            var end = city.Local(new DateTimeOffset(utc + Duration));
            return wall.ToString("HH:mm", Korean) + "–" + end.ToString(wall.Date == end.Date ? "HH:mm" : "yyyy.MM.dd HH:mm", Korean);
        }

        private static string Dated(DateTime utc, WeatherCity city)
        { return city.Name + " " + city.Local(new DateTimeOffset(utc)).ToString("yyyy.MM.dd (ddd) ", Korean) + Clock(utc, city); }

        internal static string Share(IEnumerable<DateTime> slots)
        {
            return String.Join(Environment.NewLine, slots.Distinct().OrderBy(s => s)
                .Select(s => Dated(s, Vietnam) + "  /  " + Dated(s, Korea)));
        }
    }
}
