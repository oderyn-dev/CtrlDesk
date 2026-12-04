using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorkCalendar
{
    internal sealed class QuickPlan
    {
        private static readonly Regex Relative = new Regex(
            @"^(?:(?<week>다다음\s*주|다음\s*주|차주|이번\s*주|금주|내주)(?:\s*(?<weekday>[월화수목금토일])(?:요일|욜)?)?|(?<day>오늘|내일|모레)|(?<weekday>[월화수목금토일])요일)(?:에)?(?=\s|[:：]|$)\s*[:：]?\s*");
        private static readonly Regex Absolute = new Regex(
            @"^(?:(?<month>\d{1,2})/(?<date>\d{1,2})|(?<month>\d{1,2})\s*월\s*(?<date>\d{1,2})\s*일)(?:\s*\(?[월화수목금토일](?:요일)?\)?)?(?:에)?(?=\s|$)\s*");
        private const string Hour = @"(?:(?<{0}ampm>오전|오후|아침|저녁|밤)\s*)?(?<{0}h>\d{{1,2}})(?::(?<{0}c>\d{{2}})|\s*(?<{0}k>시)(?:\s*(?<{0}m>\d{{1,2}})\s*분|\s*(?<{0}half>반))?)";
        private static readonly Regex Clock = new Regex(
            "^" + String.Format(Hour, "s") + @"(?:\s*[~\-–]\s*" + String.Format(Hour, "e") + @")?(?:\s*(?:에|부터))?(?=\s|$)\s*");
        private static readonly Regex Until = new Regex(
            @"^[~\-–]\s*" + String.Format(Hour, "e") + @"(?:\s*까지)?(?=\s|$)\s*");
        private static readonly Regex Place = new Regex(@"\s[@＠]\s*(?<place>[^@＠]+?)\s*$");
        internal WorkLine Input;
        internal DateTime? Day;
        internal bool WeekOnly;
        internal bool LaterWeek;
        internal string End = "";
        internal string Location = "";

        internal string Repeat, TimeZoneId;

        internal static QuickPlan ForEntry(string line, DateTime reference, bool inCell, ref DesignActivity activity)
        {
            activity = CalendarVisibility.ReadPrefix(ref line, activity);
            var zone = AppointmentTime.ReadPrefix(ref line);
            if (zone != null) activity = CalendarVisibility.ReadPrefix(ref line, activity);
            string kind, rest;
            DateTime first;
            bool repeating = RecurringPlan.Match(line, reference, out kind, out first, out rest);
            if (repeating && zone == null) zone = AppointmentTime.ReadPrefix(ref rest);
            var plan = Read(repeating ? rest : line, repeating ? first : reference, inCell || repeating);
            plan.Repeat = repeating ? kind : null;
            if (repeating) plan.WeekOnly = false;
            plan.TimeZoneId = zone;
            if (zone != null && (plan.WeekOnly || String.IsNullOrEmpty(plan.Input.Time)))
                throw new PlannerInputException("시간대 뒤에 시작 시각을 적어 주세요. 예: [서울] 00:30 고객 회의");
            return plan;
        }

        internal static CalendarEntry ZonedDraft(string line, DateTime day, bool inCell)
        {
            if (String.IsNullOrEmpty(line) || (line.IndexOf("[서울]", StringComparison.Ordinal) < 0 &&
                line.IndexOf("[박닌]", StringComparison.Ordinal) < 0)) return null;
            try
            {
                var activity = DesignActivity.Automatic;
                var plan = ForEntry(line, day, inCell, ref activity);
                if (plan.TimeZoneId == null || !plan.Day.HasValue) return null;
                return new PlannerAppointment { Day=PlannerStore.DayKey(plan.Day.Value), StartsAt=plan.Input.Time,
                    EndsAt=plan.End, TimeZoneId=plan.TimeZoneId }.ToEntry();
            }
            catch (PlannerInputException) { return null; }
        }

        internal static QuickPlan Read(string line, DateTime reference, bool inCell)
        {
            var location = "";
            var text = (line ?? "").Trim();
            var at = Place.Match(" " + text);
            if (at.Success && at.Index > 0)
            {
                location = at.Groups["place"].Value.Trim();
                text = (" " + text).Substring(0, at.Index).Trim();
            }
            var input = WorkClassification.Parse(text, true);
            var result = new QuickPlan { Input = input, Day = inCell ? (DateTime?)reference.Date : null, Location = location };
            var normalized = input.Title.Normalize(NormalizationForm.FormKC);
            var match = Relative.Match(normalized);
            var exact = match.Success ? Match.Empty : Absolute.Match(normalized);
            if (!match.Success && !exact.Success)
            {
                if (!inCell && input.ExplicitCategory == WorkCategory.NextWeekTask)
                {
                    result.Day = CalendarView.Monday(reference).AddDays(7);
                    result.WeekOnly = true;
                    result.LaterWeek = true;
                }
                ReadClock(result);
                return result;
            }
            var used = match.Success ? match : exact;
            var rest = WorkClassification.Parse(normalized.Substring(used.Length), true);
            if (rest.Time.Length > 0) input.Time = rest.Time;
            if (input.ExplicitCategory == WorkCategory.Automatic) input.ExplicitCategory = rest.ExplicitCategory;
            input.Title = rest.Title;
            if (exact.Success)
            {
                var day = OnDate(int.Parse(exact.Groups["month"].Value, CultureInfo.InvariantCulture),
                    int.Parse(exact.Groups["date"].Value, CultureInfo.InvariantCulture), reference);
                if (!day.HasValue) throw new PlannerInputException("날짜를 확인하세요. 예: 12/3 또는 12월 3일");
                result.Day = day;
                ReadClock(result);
                return result;
            }
            var relative = match.Groups["day"].Value;
            if (relative.Length > 0)
                result.Day = reference.Date.AddDays(relative == "오늘" ? 0 : relative == "내일" ? 1 : 2);
            else
            {
                var term = match.Groups["week"].Value.Replace(" ", "");
                var weekday = match.Groups["weekday"].Value;
                var weeks = term == "다다음주" ? 2 : term == "이번주" || term == "금주" || term == "" ? 0 : 1;
                var monday = CalendarView.Monday(reference).AddDays(7 * weeks);
                result.LaterWeek = weeks > 0;
                result.WeekOnly = weekday.Length == 0;
                result.Day = weekday.Length == 0 ? monday : monday.AddDays("월화수목금토일".IndexOf(weekday, StringComparison.Ordinal));
                if (term.Length == 0 && result.Day < reference.Date) result.Day = result.Day.Value.AddDays(7);
            }
            ReadClock(result);
            return result;
        }

        // A month/day without a year means the next such date; a date up to a month back stays in this year.
        private static DateTime? OnDate(int month, int date, DateTime reference)
        {
            if (month < 1 || month > 12 || date < 1 || date > 31) return null;
            var year = reference.Year;
            if (new DateTime(year, month, Math.Min(date, DateTime.DaysInMonth(year, month))) < reference.Date.AddDays(-31)) year++;
            if (date > DateTime.DaysInMonth(year, month)) return null;
            return new DateTime(year, month, date);
        }

        // Accepts "09:30~10:30", "오후 2시", "2시 반", "14시~16시" and "~ 10:30" after a leading time.
        private static void ReadClock(QuickPlan plan)
        {
            var input = plan.Input;
            var title = input.Title.Normalize(NormalizationForm.FormKC);
            if (input.Time.Length > 0)
            {
                var until = Until.Match(title);
                TimeSpan end;
                TimeSpan start;
                if (until.Success && TimeSpan.TryParse(input.Time, CultureInfo.InvariantCulture, out start) &&
                    Read(until, "e", start, out end))
                {
                    plan.End = Format(end);
                    input.Title = title.Substring(until.Length).Trim();
                }
                return;
            }
            var match = Clock.Match(title);
            if (!match.Success) return;
            TimeSpan begin, finish;
            if (!Read(match, "s", null, out begin)) return;
            var rest = title.Substring(match.Length).Trim();
            if (rest.Length == 0) return;
            input.Time = Format(begin);
            if (match.Groups["eh"].Success && Read(match, "e", begin, out finish)) plan.End = Format(finish);
            input.Title = rest;
            if (input.ExplicitCategory == WorkCategory.Automatic)
            {
                var again = WorkClassification.Parse(rest, false);
                input.ExplicitCategory = again.ExplicitCategory;
                input.Title = again.Title;
            }
        }

        private static bool Read(Match match, string side, TimeSpan? after, out TimeSpan time)
        {
            time = TimeSpan.Zero;
            int hour, minute = 0;
            if (!int.TryParse(match.Groups[side + "h"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out hour)) return false;
            var minutes = match.Groups[side + "c"].Success ? match.Groups[side + "c"] : match.Groups[side + "m"];
            if (minutes.Success && !int.TryParse(minutes.Value, NumberStyles.None, CultureInfo.InvariantCulture, out minute)) return false;
            if (match.Groups[side + "half"].Success) minute = 30;
            var spoken = match.Groups[side + "k"].Success;
            var period = match.Groups[side + "ampm"].Value;
            if (period == "오후" || period == "저녁" || period == "밤") { if (hour < 12) hour += 12; }
            else if (period == "오전" || period == "아침") { if (hour == 12) hour = 0; }
            else if (after.HasValue)
            {
                if (hour < 12 && hour * 60 + minute <= after.Value.TotalMinutes && hour + 12 < 24) hour += 12;
            }
            else if (spoken && match.Groups[side + "h"].Value.Length == 1 && hour >= 1 && hour <= 6) hour += 12;
            if (hour > 23 || minute > 59) return false;
            time = new TimeSpan(hour, minute, 0);
            return !after.HasValue || time > after.Value;
        }

        private static string Format(TimeSpan time) { return time.ToString("hh\\:mm", CultureInfo.InvariantCulture); }
    }
}
