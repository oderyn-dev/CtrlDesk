using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CtrlDesk
{
    internal sealed class RepeatScopePreview
    {
        private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
        internal string Dates { get; private set; }
        internal string Detail { get; private set; }
        internal string Question { get; private set; }

        // These are the existing occurrences that saving or deleting will touch.
        // A date in ExcludedDays has no reliable pointer to a separate moved appointment in older files.
        internal static RepeatScopePreview For(PlannerAppointment series, DateTime occurrence, RepeatScope scope, TimeZoneInfo desktop)
        {
            var first = PlannerStore.ParseDay(series.Day);
            var from = scope == RepeatScope.All ? first : occurrence.Date;
            DateTime? until = String.IsNullOrEmpty(series.RepeatUntil) ? (DateTime?)null : PlannerStore.ParseDay(series.RepeatUntil);
            var last = scope == RepeatScope.One ? occurrence.Date : until ?? new DateTime(9998,12,31);
            var excluded = new HashSet<string>(series.ExcludedDays ?? new string[0], StringComparer.Ordinal);
            var dates = RecurringPlan.Days(first,series.Repeat,until,from,last)
                .Where(d => !excluded.Contains(PlannerStore.DayKey(d))).Take(4).ToArray();
            var result = new RepeatScopePreview();
            if (dates.Length == 0)
            {
                result.Dates = "이 범위에 남은 회차가 없습니다.";
                result.Detail = "";
                result.Question = result.Dates;
                return result;
            }
            var basis = dates[0];
            result.Dates = String.Join(" · ", dates.Take(3).Select((d,i) =>
                Date(d,i == 0 || d.Year != dates[i-1].Year) + (i == 0 && scope != RepeatScope.One && dates.Length > 1 ? "부터" : "")));
            if (dates.Length > 3) result.Dates += " …";
            var details = new List<string>();
            if (dates.Length > 3)
                details.Add(until.HasValue ? "반복 종료 " + Date(until.Value,until.Value.Year != basis.Year) : "반복 종료일 없음");
            if (series.TimeZoneId != null)
            {
                var template = series.ToEntry();
                template.Start = basis + template.Start.TimeOfDay;
                template.End = template.Start;
                var shown = AppointmentTime.Project(template, desktop).Start.Date;
                var office = series.TimeZoneId == AppointmentTime.Seoul ? "서울" : "박닌";
                details.Add(office + " 기준" + (shown != basis ? " · PC의 첫 날짜 " + Date(shown,shown.Year != basis.Year) : ""));
            }
            if (scope != RepeatScope.One && excluded.Count > 0)
            {
                var exceptions = ExcludedInRange(excluded,series,first,until,from,last).Take(3).ToArray();
                if (exceptions.Length > 0) details.Add("개별 변경·삭제로 제외  " + String.Join(" · ",exceptions.Take(2).Select(d => Date(d,d.Year != basis.Year))) +
                    (exceptions.Length > 2 ? " …" : ""));
            }
            result.Detail = String.Join("\n",details);
            var question = scope == RepeatScope.One ? "이 회차를 삭제할까요?" :
                scope == RepeatScope.Following ? "이 회차부터 이후 일정을 삭제할까요?" : "반복 일정 전체를 삭제할까요?";
            result.Question = question + "\n\n" + result.Dates + (result.Detail.Length > 0 ? "\n" + result.Detail : "");
            return result;
        }

        private static IEnumerable<DateTime> ExcludedInRange(IEnumerable<string> excluded, PlannerAppointment series,
            DateTime first, DateTime? until, DateTime from, DateTime last)
        {
            string startKey = PlannerStore.DayKey(from), endKey = PlannerStore.DayKey(last);
            foreach (var key in excluded.OrderBy(k => k,StringComparer.Ordinal))
            {
                if (String.CompareOrdinal(key,startKey) < 0) continue;
                if (String.CompareOrdinal(key,endKey) > 0) yield break;
                DateTime day;
                if (DateTime.TryParseExact(key,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out day) &&
                    RecurringPlan.Days(first,series.Repeat,until,day,day).Any()) yield return day;
            }
        }

        private static string Date(DateTime day, bool year)
        { return day.ToString(year ? "yyyy.M.d (ddd)" : "M.d (ddd)", Korean); }
    }
}
