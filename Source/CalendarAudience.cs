using System;
using System.Collections.Generic;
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
                String.IsNullOrWhiteSpace(entry.Worker) &&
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
                Id = entry.Id == null ? null : CalendarSource.KeyFor("busy", entry.Id), Title = "개인 일정 · 바쁨", Start = entry.Start, End = entry.End,
                AllDay = entry.AllDay, IsBusyPlaceholder = true, Category = WorkCategory.Schedule
            };
        }

        internal static IEnumerable<CalendarEntry> Grid(IEnumerable<CalendarEntry> entries, CalendarAudience view)
        {
            return entries.Select(entry => ForView(entry, view)).Where(entry => entry != null);
        }
    }
}
