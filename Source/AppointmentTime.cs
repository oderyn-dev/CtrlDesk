using System;
using System.Globalization;

namespace WorkCalendar
{
    internal static class AppointmentTime
    {
        internal const string Seoul = "Korea Standard Time", BacNinh = "SE Asia Standard Time";
        internal static readonly string[] Ids = { null, Seoul, BacNinh };
        internal static readonly string[] Labels = { "PC 현지 시각", "서울 · 한국", "박닌 · 베트남" };
        private static readonly TimeZoneInfo korea = TimeZoneInfo.FindSystemTimeZoneById(Seoul);
        private static readonly TimeZoneInfo vietnam = TimeZoneInfo.FindSystemTimeZoneById(BacNinh);
        private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");

        private static TimeZoneInfo Zone(string id)
        {
            if (id == Seoul) return korea;
            if (id == BacNinh) return vietnam;
            throw new PlannerInputException("지원하는 일정 시간대를 선택하세요.");
        }

        internal static string ReadPrefix(ref string line)
        {
            var text = (line ?? "").TrimStart();
            string id = text.StartsWith("[서울]", StringComparison.Ordinal) ? Seoul :
                text.StartsWith("[박닌]", StringComparison.Ordinal) ? BacNinh : null;
            if (id != null) line = text.Substring(4).TrimStart();
            return id;
        }

        private static DateTime Utc(DateTime wall, TimeZoneInfo from)
        {
            wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            if (from.IsInvalidTime(wall)) throw new PlannerInputException("이 시각은 해당 지역의 시계 변경으로 건너뜁니다. 다른 시각을 선택하세요.");
            if (from.IsAmbiguousTime(wall))
            {
                var offsets = from.GetAmbiguousTimeOffsets(wall);
                return new DateTimeOffset(wall, offsets[0] > offsets[1] ? offsets[0] : offsets[1]).UtcDateTime;
            }
            return TimeZoneInfo.ConvertTimeToUtc(wall, from);
        }

        private static DateTime Wall(DateTime utc, TimeZoneInfo zone)
        { return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(utc, zone), DateTimeKind.Unspecified); }

        internal static void Validate(CalendarEntry template)
        {
            if (template.TimeZoneId == null) return;
            var from = Zone(template.TimeZoneId);
            Utc(template.Start, from);
            Utc(template.End, from);
        }

        // Templates are expressed on the originating wall clock. Projection only touches a copy.
        internal static CalendarEntry Project(CalendarEntry template, TimeZoneInfo desktop, bool skipInvalid = false)
        {
            if (template.TimeZoneId == null || template.AllDay || template.WeekOnly) return template;
            var from = Zone(template.TimeZoneId);
            if (skipInvalid && (from.IsInvalidTime(template.Start) || from.IsInvalidTime(template.End))) return null;
            var result = template.Copy();
            result.OriginStart = template.Start;
            result.OriginEnd = template.End;
            result.StartUtc = Utc(template.Start, from);
            result.Start = Wall(result.StartUtc.Value, desktop);
            result.EndUtc = Utc(template.End, from);
            result.End = Wall(result.EndUtc.Value, desktop);
            return result;
        }

        // The move target is a desktop calendar date; a zoned meeting keeps its originating wall-clock time.
        internal static CalendarEntry MoveTo(CalendarEntry item, DateTime day, TimeZoneInfo desktop)
        {
            try
            {
                var proposal = item.Copy();
                var delta = day.Date - item.Start.Date;
                proposal.Start = (item.OriginStart ?? item.Start) + delta;
                proposal.End = (item.OriginEnd ?? item.End) + delta;
                var projected = Project(proposal, desktop);
                if (projected.Start.Date == day.Date) return projected;
                delta = day.Date - projected.Start.Date;
                proposal.Start += delta;
                proposal.End += delta;
                projected = Project(proposal, desktop);
                return projected.Start.Date == day.Date ? projected : null;
            }
            catch (ArgumentOutOfRangeException) { return null; }
            catch (PlannerInputException) { return null; }
        }

        internal static string Dual(DateTime start, DateTime end, string id)
        {
            if (id == null) return null;
            var from = Zone(id);
            var first = Utc(start, from);
            var last = Utc(end, from);
            var kr = Wall(first, korea);
            var vn = Wall(first, vietnam);
            var sameYear = kr.Year == vn.Year && kr.Year == Wall(last, korea).Year && vn.Year == Wall(last, vietnam).Year;
            var fmt = sameYear ? "M'/'d (ddd) HH:mm" : "yyyy'/'M'/'d (ddd) HH:mm";
            return "서울 " + LocalRange(kr, Wall(last, korea), fmt) + "  ·  박닌 " + LocalRange(vn, Wall(last, vietnam), fmt);
        }

        internal static string Dual(CalendarEntry item)
        {
            return item.OriginStart.HasValue && item.OriginEnd.HasValue
                ? Dual(item.OriginStart.Value, item.OriginEnd.Value, item.TimeZoneId) : null;
        }

        private static string LocalRange(DateTime start, DateTime end, string format)
        {
            var text = start.ToString(format, Korean);
            if (end <= start) return text;
            return text + "–" + end.ToString(start.Date == end.Date ? "HH:mm" : format, Korean);
        }

        internal static DateTime Near(DateTime day, int offset)
        {
            var ticks = day.Date.Ticks + offset * TimeSpan.TicksPerDay;
            return new DateTime(Math.Max(0, Math.Min(DateTime.MaxValue.Date.Ticks, ticks)));
        }

        internal static DateTime OccurrenceDay(string id, DateTime fallback)
        {
            var at = id == null ? -1 : id.IndexOf('@');
            DateTime day;
            return at >= 0 && DateTime.TryParseExact(id.Substring(at + 1), "yyyyMMdd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out day) ? day : fallback.Date;
        }
    }
}
