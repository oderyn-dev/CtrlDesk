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
        // A one-line appointment can have a start time only. Treat it as a point in time.
        internal static string[] Overlaps(IEnumerable<CalendarEntry> entries, DateTime day)
        {
            var start = day.Date;
            var end = start.AddDays(1);
            var timed = entries.Where(e => e.OccursOn(day) && !e.AllDay && !e.IsTask && !e.ShowAsFree &&
                !e.WeekOnly && String.IsNullOrWhiteSpace(e.Worker)).OrderBy(e => e.Start).ToArray();
            var labels = new SortedSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < timed.Length; i++)
            {
                var a = timed[i];
                for (int j = i + 1; j < timed.Length; j++)
                {
                    var b = timed[j];
                    if (b.Start > a.End) break;
                    if (!Personal(a.Activity) && !Personal(b.Activity)) continue;
                    if (b.Start == a.End && b.Start != a.Start) continue;
                    var from = b.Start < start ? start : b.Start;
                    var to = a.End < b.End ? a.End : b.End;
                    if (to > end) to = end;
                    if (to < from || from >= end) continue;
                    labels.Add(from.ToString("HH:mm") + (from == to ? "" : "–" + (to == end ? "24:00" : to.ToString("HH:mm"))));
                }
            }
            return labels.ToArray();
        }
        internal static CalendarEntry ForView(CalendarEntry entry, CalendarAudience view)
        {
            if (Includes(view, entry.Activity)) return entry;
            if (view != CalendarAudience.Work || entry.IsTask || entry.WeekOnly || entry.ShowAsFree) return null;
            return new CalendarEntry
            {
                Id = "busy-" + entry.Id, Title = "개인 일정 · 바쁨", Start = entry.Start, End = entry.End,
                AllDay = entry.AllDay, IsBusyPlaceholder = true, Category = WorkCategory.Schedule
            };
        }

        internal static IEnumerable<CalendarEntry> Grid(IEnumerable<CalendarEntry> entries, CalendarAudience view)
        {
            return entries.Select(entry => ForView(entry, view)).Where(entry => entry != null);
        }
    }
}
