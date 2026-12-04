using System;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace WorkCalendar
{
    internal sealed class CalendarEntry
    {
        internal string Id;
        internal string Title;
        internal string Calendar;
        internal string SubscriptionKey;
        internal SubscriptionView SubscriptionView;
        internal CalendarAttachment Attachment;
        internal bool SourcePrivate, ExcludeFromAI;
        internal CalendarEntry Copy() { return (CalendarEntry)MemberwiseClone(); }
        internal string Description;
        internal string Location;
        internal string TimeZoneId;
        internal DateTime? OriginStart, OriginEnd, StartUtc, EndUtc;
        internal DateTime OccurrenceDay { get { return (OriginStart ?? Start).Date; } }
        internal DateTime Start;
        internal DateTime End;
        internal bool AllDay;
        internal bool WeekOnly;
        internal bool IsLocal;
        internal bool IsTask;
        internal bool IsBusyPlaceholder { get; set; }
        internal string ReviewMeetingId { get; set; }
        internal bool ShowAsFree;
        internal bool Completed;
        internal WorkCategory Category;
        internal DesignActivity Activity;
        internal string Color;
        internal string CategoryLabel { get { return IsLocal ? WorkClassification.Label(Category) : ""; } }

        internal DateTime LastDay { get { return End > Start ? End.AddTicks(-1).Date : Start.Date; } }

        internal bool InPeriod(DateTime first, DateTime last)
        {
            if (WeekOnly) return CalendarView.Monday(Start) <= last && CalendarView.Monday(Start).AddDays(6) >= first;
            return Start.Date <= last && LastDay >= first;
        }

        internal bool OccursOn(DateTime day)
        {
            return !WeekOnly && Start < day.Date.AddDays(1) && (End > day.Date || Start.Date == day.Date);
        }

        internal string DateLabel
        {
            get
            {
                if (WeekOnly) return Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " 주 · 요일 미정";
                return AllDay ? Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " · 종일" :
                    Start.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            }
        }

        internal string TimeOn(DateTime day)
        {
            if (AllDay) return "종일";
            return Start.Date == day.Date ? Start.ToString("HH:mm", CultureInfo.InvariantCulture) : "계속";
        }

        internal static string TimeRangeOn(DateTime day, DateTime start, DateTime end)
        {
            var date = day.Date;
            var from = start < date ? date : start;
            var time = from.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (end <= from) return time;
            return time + "–" + (end >= date.AddDays(1) ? "24:00" : end.ToString("HH:mm", CultureInfo.InvariantCulture));
        }
    }

    internal sealed class TodoEntry
    {
        internal string Id;
        internal string Title;
        internal string Description;
        internal DateTime? Due;
        internal DateTime? Planned;
        internal string DeviceVersion;
        internal TimeSpan? DueTime;
        internal bool Completed;
        internal bool WeekOnly;
        internal WorkCategory Category;
        internal DesignActivity Activity;
        internal string Color;
        internal string CategoryLabel { get { return WorkClassification.Label(Category); } }
        internal string StatusLabel { get { return Completed ? "완료" : "미완료"; } }
        internal string DueLabel
        {
            get
            {
                if (!Due.HasValue) return "";
                var deadline = Due.Value.Add(DueTime ?? TimeSpan.Zero);
                if (WeekOnly) return deadline.ToString("M/d") + " 주 · 요일 미정";
                return deadline.ToString(DueTime.HasValue ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd", CultureInfo.InvariantCulture) + " 마감";
            }
        }

        internal CalendarEntry OnCalendar()
        {
            var day = Due.Value;
            var start = day.Add(DueTime ?? TimeSpan.Zero);
            return new CalendarEntry
            {
                Id = Id, Title = Title, Description = Description, Start = start,
                End = DueTime.HasValue ? start : day.AddDays(1), AllDay = !DueTime.HasValue,
                IsLocal = true, IsTask = true, Completed = Completed, Category = Category, Activity = Activity, WeekOnly = WeekOnly, Color = Color
            };
        }

        internal System.Collections.Generic.IEnumerable<CalendarEntry> CalendarDates()
        {
            if (Planned.HasValue && (Planned != Due || WeekOnly))
                yield return new CalendarEntry { Id = Id, Title = "작업 · " + Title, Start = Planned.Value, End = Planned.Value.AddDays(1),
                    IsTask = true, IsLocal = true, AllDay = true, Completed = Completed, Activity = Activity, Category = Category, Color = Color, ShowAsFree = true };
            if (Due.HasValue) yield return OnCalendar();
        }
    }

    internal static class CloudText
    {
        private static readonly Regex Markup = new Regex(
            @"<(?:br\s*/?|/p|/div|/li)\s*>|</?[A-Za-z][^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Space = new Regex(@"\s+", RegexOptions.CultureInvariant);

        internal static string Plain(string value, bool html)
        {
            if (String.IsNullOrWhiteSpace(value)) return "";
            return html ? WebUtility.HtmlDecode(Markup.Replace(value, " ")).Trim() : value.Trim();
        }

        internal static string Preview(string value)
        {
            var single = Space.Replace(value ?? "", " ").Trim();
            return single.Length <= 145 ? single : single.Substring(0, 145) + "…";
        }

        internal static string Label(string value, string fallback)
        {
            return String.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }
    }

    public sealed class CloudCredentials
    {
        public string ClientId { get; set; }
        public string ClientSecret { get; set; }
        public CloudSession Session { get; set; }
    }

    public sealed class CloudSession
    {
        public string AccessToken { get; set; }
        public string RefreshToken { get; set; }
        public DateTime ExpiresUtc { get; set; }
    }
}
