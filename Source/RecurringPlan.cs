using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorkCalendar
{
    // Repeating appointments are stored once and expanded into dated entries when the planner publishes.
    // An occurrence id is "<series id>@yyyyMMdd"; the editor uses the date to apply the chosen scope.
    internal static class RecurringPlan
    {
        internal const string Daily = "daily", Weekdays = "weekdays", Weekly = "weekly", Monthly = "monthly";
        internal static readonly string[] Kinds = { "", Daily, Weekdays, Weekly, Monthly };
        internal static readonly string[] Labels = { "반복 안 함", "매일", "평일 (월~금)", "매주", "매월" };
        private const int Limit = 600;
        private static readonly Regex Prefix = new Regex(
            @"^(?:(?<daily>매일)|(?<weekdays>평일|주중\s*매일)|(?<weekly>매주)\s*(?<weekday>[월화수목금토일])?(?:요일|욜)?|(?<monthly>매월|매달)\s*(?:(?<date>\d{1,2})\s*일|(?<last>말일))?)(?:에|마다)?(?=\s|$)\s*");

        private static readonly Regex Clock = new Regex(@"^(?:\d{1,2}(?::\d{2}|\s*시)|(?:오전|오후|아침|저녁)\s*\d)");

        internal static bool IsRepeating(string kind) { return !String.IsNullOrEmpty(Normalize(kind)); }

        internal static string Normalize(string kind)
        {
            var k = (kind ?? "").Trim().ToLowerInvariant();
            return Array.IndexOf(Kinds, k) > 0 ? k : "";
        }

        internal static string Label(string kind) { return Labels[Math.Max(0, Array.IndexOf(Kinds, Normalize(kind)))]; }

        internal static string SeriesId(string id)
        {
            if (id == null) return null;
            var at = id.IndexOf('@');
            return at < 0 ? id : id.Substring(0, at);
        }

        internal static string OccurrenceId(string series, DateTime day)
        {
            return series + "@" + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        // "매주 월 09:00 주간회의" → weekly from the next Monday on or after the reference day, rest "09:00 주간회의".
        internal static bool Match(string line, DateTime reference, out string kind, out DateTime first, out string rest)
        {
            kind = ""; first = reference.Date; rest = line ?? "";
            var text = rest.Trim().Normalize(NormalizationForm.FormKC);
            var m = Prefix.Match(text);
            if (!m.Success || m.Length == 0) return false;
            rest = text.Substring(m.Length).Trim();
            if (rest.Length == 0) return false;
            // A bare "평일" is often part of a title ("평일 근무표"); it repeats only when a time follows.
            if (m.Groups["weekdays"].Value == "평일" && !Clock.IsMatch(rest)) { rest = line ?? ""; return false; }
            if (m.Groups["daily"].Success) kind = Daily;
            else if (m.Groups["weekdays"].Success)
            {
                kind = Weekdays;
                while (first.DayOfWeek == DayOfWeek.Saturday || first.DayOfWeek == DayOfWeek.Sunday) first = first.AddDays(1);
            }
            else if (m.Groups["weekly"].Success)
            {
                kind = Weekly;
                var day = m.Groups["weekday"].Value;
                if (day.Length > 0)
                {
                    var target = ("일월화수목금토".IndexOf(day, StringComparison.Ordinal));
                    while ((int)first.DayOfWeek != target) first = first.AddDays(1);
                }
            }
            else
            {
                kind = Monthly;
                int date = 31;
                var dated = m.Groups["last"].Success;
                if (!dated && m.Groups["date"].Success)
                {
                    if (!Int32.TryParse(m.Groups["date"].Value, out date)) return false;
                    dated = true;
                }
                if (dated)
                {
                    // The series starts in the first month that has that date, so later months keep it ("31일", "말일").
                    if (date < 1 || date > 31) return false;
                    var month = new DateTime(first.Year, first.Month, 1);
                    while (date > DateTime.DaysInMonth(month.Year, month.Month) || new DateTime(month.Year, month.Month, date) < first)
                        month = month.AddMonths(1);
                    first = new DateTime(month.Year, month.Month, date);
                }
            }
            return true;
        }

        private static DateTime OnDay(int year, int month, int day)
        {
            return new DateTime(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));
        }

        internal static IEnumerable<DateTime> Days(DateTime first, string kind, DateTime? until, DateTime from, DateTime to)
        {
            kind = Normalize(kind);
            if (kind.Length == 0) { if (first >= from && first <= to) yield return first; yield break; }
            var last = until.HasValue && until.Value < to ? until.Value : to;
            var count = 0;
            for (var step = 0; count < Limit; step++)
            {
                DateTime day;
                if (kind == Monthly) day = OnDay(first.AddMonths(step).Year, first.AddMonths(step).Month, first.Day);
                else if (kind == Weekly) day = first.AddDays(7 * step);
                else day = first.AddDays(step);
                if (day > last) yield break;
                if (kind == Weekdays && (day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday)) continue;
                if (day < from) continue;
                count++;
                yield return day;
            }
        }
    }
}
