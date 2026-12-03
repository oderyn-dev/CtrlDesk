using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WorkCalendar
{
    public enum CalendarAudience { All, Work, Life }
    internal static class CalendarVisibility
    {
        internal static string Label(CalendarAudience view)
        {return view==CalendarAudience.Work?"업무":view==CalendarAudience.Life?"생활":"전체";}
        internal static bool Personal(DesignActivity activity)
        {return activity==DesignActivity.Family || activity==DesignActivity.Social;}
        internal static bool Includes(CalendarAudience view,DesignActivity activity)
        {return view==CalendarAudience.All || (view==CalendarAudience.Life)==Personal(activity);}
        internal static DesignActivity ReadPrefix(ref string text,DesignActivity fallback)
        {
            var value=(text??"").TrimStart();
            foreach(var tag in new[]{"[가족]","[모임]","[업무]"})
                if(value.StartsWith(tag,StringComparison.Ordinal))
                {
                    text=value.Substring(tag.Length).TrimStart();
                    return tag=="[가족]"?DesignActivity.Family:tag=="[모임]"?DesignActivity.Social:DesignActivity.General;
                }
            return fallback;
        }
        internal static bool CanConflict(CalendarEntry entry)
        {
            return entry != null && !entry.AllDay && !entry.IsTask && !entry.WeekOnly && !entry.ShowAsFree &&
                !(entry.IsLocal && entry.Category == WorkCategory.Note);
        }

        private sealed class ConflictPeriod
        {
            internal DateTime Start;
            internal DateTime End;
        }

        internal static string[] Overlaps(IEnumerable<CalendarEntry> entries, DateTime day, CalendarAudience view = CalendarAudience.All)
        {
            var start = day.Date;
            var end = start.AddDays(1);
            var active = new List<CalendarEntry>();
            var periods = new List<ConflictPeriod>();
            var timed = entries.Where(e => CanConflict(e) && e.OccursOn(day)).OrderBy(e => e.Start);
            foreach (var entry in timed)
            {
                // A meeting ending at this instant leaves time for the next one. Two start-only
                // appointments at the same instant still conflict.
                active.RemoveAll(other => other.Start < entry.Start && other.End <= entry.Start);
                var from = entry.Start < start ? start : entry.Start;
                var until = entry.End < entry.Start ? entry.Start : entry.End;
                if (until > end) until = end;
                var inView = Details(view, entry);
                DateTime? sharedUntil = null;
                foreach (var other in active)
                {
                    if (!inView && !Details(view, other)) continue;
                    if (!String.IsNullOrEmpty(entry.Id) && entry.Id == other.Id && entry.Start == other.Start) continue;
                    var otherEnd = other.End < other.Start ? other.Start : other.End;
                    var sharedEnd = otherEnd < until ? otherEnd : until;
                    if (!sharedUntil.HasValue || sharedEnd > sharedUntil.Value) sharedUntil = sharedEnd;
                }
                active.Add(entry);
                if (!sharedUntil.HasValue || sharedUntil.Value < from) continue;
                var previous = periods.LastOrDefault();
                if (previous == null || previous.End < from)
                    periods.Add(new ConflictPeriod { Start = from, End = sharedUntil.Value });
                else if (sharedUntil.Value > previous.End)
                    previous.End = sharedUntil.Value;
            }
            return periods.Select(p => CalendarEntry.TimeRangeOn(day, p.Start, p.End)).ToArray();
        }
        // A point appointment occupies its stated instant. A timed appointment releases its end instant.
        internal static string[] MoveConflicts(CalendarEntry source, CalendarEntry proposal, IEnumerable<CalendarEntry> appointments)
        {
            if (!ReservesTime(proposal)) return new string[0];
            var periods = new List<ConflictPeriod>();
            foreach (var other in appointments.Where(ReservesTime).OrderBy(e => e.Start))
            {
                if (other.IsLocal == source.IsLocal && other.Id == source.Id && other.Start == source.Start) continue;
                var start = other.Start > proposal.Start ? other.Start : proposal.Start;
                var end = other.End < proposal.End ? other.End : proposal.End;
                if (start > end || EndsAt(other, start) || EndsAt(proposal, start)) continue;
                var previous = periods.LastOrDefault();
                if (previous == null || previous.End < start)
                    periods.Add(new ConflictPeriod { Start = start, End = end });
                else if (end > previous.End) previous.End = end;
            }
            return periods.Select(p => ClockRange(p.Start, p.End, proposal.Start.Date)).ToArray();
        }

        private static bool EndsAt(CalendarEntry entry, DateTime instant)
        {
            return entry.End == instant && entry.Start < instant;
        }

        internal static bool ReservesTime(CalendarEntry entry)
        {
            return CanConflict(entry) || (entry != null && entry.AllDay && !entry.WeekOnly && !entry.IsTask && !entry.ShowAsFree &&
                (entry.SubscriptionKey != null || entry.Category != WorkCategory.Note && entry.Activity == DesignActivity.Commission));
        }

        internal static string ClockRange(DateTime start, DateTime end, DateTime target)
        {
            var prefix = start.Date == target.Date ? "" : start.ToString("M/d ", CultureInfo.InvariantCulture);
            var first = prefix + start.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (end <= start) return first;
            if (end.Date == start.Date) return first + "–" + end.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (end.TimeOfDay == TimeSpan.Zero && (end.Date - start.Date).Days == 1)
                return first + "–24:00";
            return first + "–" + end.ToString("M/d HH:mm", CultureInfo.InvariantCulture);
        }

        internal static bool Details(CalendarAudience view, CalendarEntry entry)
        {
            if (view == CalendarAudience.All) return true;
            if (entry.SourcePrivate) return view == CalendarAudience.Life;
            if (String.IsNullOrEmpty(entry.SubscriptionKey)) return Includes(view, entry.Activity);
            return view == CalendarAudience.Work ? entry.SubscriptionView == SubscriptionView.Work && !Personal(entry.Activity) :
                entry.SubscriptionView == SubscriptionView.Life || Personal(entry.Activity);
        }

        internal static CalendarEntry ForView(CalendarEntry entry, CalendarAudience view)
        {
            if (Details(view, entry)) return entry;
            if (view != CalendarAudience.Work || entry.IsTask || entry.WeekOnly || entry.ShowAsFree) return null;
            return new CalendarEntry
            {
                Id = entry.Id == null ? null : CalendarSource.KeyFor("busy", entry.Id), Title = "개인 일정 · 바쁨", Start = entry.Start, End = entry.End, StartUtc = entry.StartUtc, EndUtc = entry.EndUtc,
                AllDay = entry.AllDay, IsBusyPlaceholder = true, Category = WorkCategory.Schedule
            };
        }

        internal static IEnumerable<CalendarEntry> Grid(IEnumerable<CalendarEntry> entries, CalendarAudience view)
        {
            return entries.Select(entry => ForView(entry, view)).Where(entry => entry != null);
        }
    }
}
