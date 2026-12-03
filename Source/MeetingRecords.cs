using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace WorkCalendar
{
    public sealed class MeetingEvidence
    {
        public string FileName { get; set; }
        public string ArchivedPath { get; set; }
        public string Revision { get; set; }
        public string Location { get; set; }
        public int? PdfPage { get; set; }
        public string Digest { get; set; }
        internal bool SameReference(MeetingEvidence other)
        {
            return other != null && FileName == other.FileName && Revision == other.Revision &&
                Location == other.Location && PdfPage == other.PdfPage && String.Equals(Digest, other.Digest, StringComparison.OrdinalIgnoreCase);
        }
    }

    public sealed class MeetingRecord
    {
        public string EventId { get; set; }
        public string Title { get; set; }
        public string Day { get; set; }
        public string Owner { get; set; }
        public string Project { get; set; }
        public string[] ActionIds { get; set; }
        public string CheckDay { get; set; }
        public string Question { get; set; }
        public string Answer { get; set; }
        public string DrawingValue { get; set; }
        public string SheetValue { get; set; }
        public MeetingEvidence[] Files { get; set; }
        public string ReviewState { get; set; }
        public MeetingReviewEntry[] ReviewHistory { get; set; }
        internal bool HasReviewBaseline;
        internal string OriginalOwner, OriginalCheckDay, OriginalReviewId;
        internal string LastReviewId { get { return ReviewHistory == null || ReviewHistory.Length == 0 ? null : ReviewHistory[ReviewHistory.Length - 1].Id; } }
        internal MeetingRecord ForEditing()
        {
            var draft = Copy();
            draft.HasReviewBaseline = true; draft.OriginalOwner = Owner; draft.OriginalCheckDay = CheckDay; draft.OriginalReviewId = LastReviewId;
            return draft;
        }
        internal MeetingRecord Copy() { return (MeetingRecord)MemberwiseClone(); }
    }

    internal enum RepeatScope { One, Following, All }

    internal sealed partial class PlannerStore
    {
        internal MeetingRecord[] Meetings { get { return document.Meetings ?? new MeetingRecord[0]; } }

        internal MeetingRecord[] WorkMeetings { get { return WorkMeetingsFor(null); } }
        internal MeetingRecord[] WorkMeetingsFor(IEnumerable<CalendarEntry> external)
        {
            var personal = new HashSet<string>(document.Appointments.Where(a => CalendarVisibility.Personal(a.Activity)).Select(a => a.Id));
            if (external != null) personal.UnionWith(external.Where(e => CalendarVisibility.Personal(e.Activity)).Select(e => e.Id));
            return Meetings.Where(m => !personal.Contains(m.EventId) && !personal.Contains(RecurringPlan.SeriesId(m.EventId))).ToArray();
        }

        internal MeetingRecord Meeting(CalendarEntry entry)
        {
            var found = Meetings.FirstOrDefault(m => m.EventId == entry.Id);
            return (found ?? new MeetingRecord { EventId = entry.Id, Day = DayKey(entry.Start), Title = entry.Title }).ForEditing();
        }

        internal void SaveMeeting(MeetingRecord meeting)
        {
            var current = Meetings.FirstOrDefault(m => m.EventId == meeting.EventId);
            var reply = current == null || (!meeting.HasReviewBaseline || current.LastReviewId == meeting.OriginalReviewId)
                ? meeting.Answer : null;
            SaveMeetingReview(meeting, current != null && reply == current.Answer ? null : reply, null, null);
        }

        internal PlannerTask AddMeetingAction(MeetingRecord meeting,string title,DateTime? due)
        {
            if(String.IsNullOrWhiteSpace(meeting.EventId))throw new PlannerInputException("회의를 먼저 선택하세요.");
            title=RequiredTitle(title);
            var deadline=due.HasValue?DayKey(due.Value):null;
            var current = Meetings.FirstOrDefault(m => m.EventId == meeting.EventId) ?? meeting;
            var ids = current.ActionIds ?? new string[0];
            var existing=ids.Select(Task).FirstOrDefault(t=>t!=null && t.Title==title && t.DueDay==deadline);
            if(existing!=null)return existing;
            var action=new PlannerTask {Id=Guid.NewGuid().ToString("N"),Title=title,DueDay=deadline,Category=WorkCategory.Task,
                Activity=WorkClassification.ActivityFor(title,DesignActivity.Automatic)};
            action.ToEntry();
            var updated=current.Copy();updated.ActionIds=ids.Concat(new[]{action.Id}).Distinct().ToArray();
            Commit(new PlannerDocument {Appointments=document.Appointments,Tasks=document.Tasks.Concat(new[]{action}).ToArray(),
                Meetings=Meetings.Where(m=>m.EventId!=meeting.EventId).Concat(new[]{updated}).ToArray()});
            meeting.ActionIds=updated.ActionIds;
            return action;
        }

        internal void EditOccurrence(string id, DateTime occurrence, PlannerAppointment edit, RepeatScope scope)
        {
            var original = Appointment(id);
            if (original == null) throw new PlannerInputException("일정을 찾을 수 없습니다.");
            var first = ParseDay(original.Day);
            bool recurring = RecurringPlan.IsRepeating(original.Repeat);
            if (!recurring || scope == RepeatScope.Following && occurrence.Date == first) scope = RepeatScope.All;
            var saved = document.Appointments.Where(x => x.Id != original.Id).ToList();
            var enteredDay = edit == null ? occurrence.Date : ParseDay(edit.Day);
            var delta = (enteredDay - occurrence.Date).Days;
            var moveMonthEnd = scope != RepeatScope.One && original.Repeat == RecurringPlan.MonthEnd &&
                edit != null && edit.Repeat == RecurringPlan.MonthEnd;
            var months = (enteredDay.Year - occurrence.Year) * 12 + enteredDay.Month - occurrence.Month;
            Func<DateTime, DateTime> moveDay = day => moveMonthEnd
                ? RecurringPlan.LastOfMonth(day.AddMonths(months)) : day.AddDays(delta);
            var key = DayKey(occurrence);
            var previousDays = original.ExcludedDays ?? new string[0];
            if (scope == RepeatScope.One)
            {
                var series = original.Copy();
                series.ExcludedDays = previousDays.Concat(new[] { key }).Distinct().ToArray();
                saved.Add(series);
            }
            if (scope == RepeatScope.Following)
            {
                var past = original.Copy();
                past.RepeatUntil = DayKey(occurrence.AddDays(-1));
                past.ExcludedDays = previousDays.Where(x => String.CompareOrdinal(x, key) < 0).ToArray();
                saved.Add(past);
            }
            if (edit != null)
            {
                edit = edit.Copy();
                edit.Id = scope == RepeatScope.All ? original.Id : Guid.NewGuid().ToString("N");
                if (scope == RepeatScope.One) { edit.Repeat = null; edit.RepeatUntil = null; edit.ExcludedDays = null; }
                else
                {
                    if (moveMonthEnd)
                    {
                        var anchor = moveDay(scope == RepeatScope.All ? first : occurrence.Date);
                        if (!String.IsNullOrEmpty(edit.EndDay)) edit.EndDay = DayKey(anchor + (ParseDay(edit.EndDay) - enteredDay));
                        edit.Day = DayKey(anchor);
                    }
                    else if (scope == RepeatScope.All && recurring)
                    {
                        var shift = (first - occurrence.Date).Days;
                        edit.Day = DayKey(ParseDay(edit.Day).AddDays(shift));
                        if (!String.IsNullOrEmpty(edit.EndDay)) edit.EndDay = DayKey(ParseDay(edit.EndDay).AddDays(shift));
                    }
                    edit.ExcludedDays = previousDays.Where(x => scope == RepeatScope.All || String.CompareOrdinal(x, key) >= 0)
                        .Select(x => DayKey(moveDay(ParseDay(x)))).ToArray();
                }
                ValidateAppointment(edit);
                saved.Add(edit);
            }
            var links = Meetings.Select(m =>
            {
                DateTime day;
                if (edit == null || RecurringPlan.SeriesId(m.EventId) != original.Id || !DateTime.TryParseExact(m.Day, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out day) || (scope == RepeatScope.One && day != occurrence.Date) ||
                    (scope == RepeatScope.Following && day < occurrence.Date)) return m;
                var moved = m.Copy();
                moved.Day = DayKey(moveDay(day));
                moved.Title = edit.Title;
                // Historical material and its archived path stay attached when the meeting moves.
                if (RecurringPlan.IsRepeating(edit.Repeat)) moved.EventId = RecurringPlan.OccurrenceId(edit.Id, ParseDay(moved.Day));
                else if (!recurring || day == occurrence.Date || scope == RepeatScope.One) moved.EventId = edit.Id;
                return moved;
            }).ToArray();
            var colors = new Dictionary<string,string>(document.Colors ?? new Dictionary<string,string>());
            string color;
            if (edit != null && colors.TryGetValue(original.Id, out color)) colors[edit.Id] = color;
            Commit(new PlannerDocument { Appointments = saved.ToArray(), Tasks = document.Tasks, Meetings = links, Colors = colors });
        }

        internal static CalendarEntry[] WorkConflicts(IEnumerable<CalendarEntry> calendar, string worker, DateTime start, DateTime end, string except = null)
        {
            return calendar.Where(e => !e.ShowAsFree && !e.WeekOnly && e.Id != except && !String.IsNullOrWhiteSpace(e.Worker) &&
                String.Equals(e.Worker.Trim(), worker.Trim(), StringComparison.CurrentCultureIgnoreCase) && e.Start < end && e.End > start)
                .OrderBy(e => e.Start).ToArray();
        }

        private void CheckNewAssignments(PlannerDocument next)
        {
            var changes=next.Appointments.Where(a=>!String.IsNullOrWhiteSpace(a.Worker) && !a.ShowAsFree && !a.WeekOnly &&
                !document.Appointments.Contains(a)).ToArray();
            if(changes.Length==0)return;
            var assigned=next.Appointments.Where(a=>!String.IsNullOrWhiteSpace(a.Worker)).SelectMany(a=>Expand(a,DateTime.Today)).ToArray();
            foreach(var change in changes)
                foreach(var e in Expand(change,DateTime.Today))
                {
                    var hit=WorkConflicts(assigned,e.Worker,e.Start,e.End,e.Id).FirstOrDefault();
                    if(hit!=null)throw new PlannerInputException(e.Worker+" · "+(e.Start>hit.Start?e.Start:hit.Start).ToString("M.d HH:mm")+"–"+
                        (e.End<hit.End?e.End:hit.End).ToString("HH:mm")+" 중복 · "+hit.Title);
                }
        }

        internal DateTime? NextCrewSlot(string worker, DateTime start, TimeSpan duration)
        {
            if (duration <= TimeSpan.Zero) return null;
            var day = start.Date;
            for (var t = start; t + duration <= day.AddHours(18); t = t.AddMinutes(15))
                if (t >= day.AddHours(8) && (t + duration <= day.AddHours(12) || t >= day.AddHours(13)) &&
                    WorkConflicts(Events, worker, t, t + duration).Length == 0) return t;
            return null;
        }

        internal void AssignCrew(string worker, string job, DateTime day, string from, string to)
        {
            if (String.IsNullOrWhiteSpace(worker) || String.IsNullOrWhiteSpace(job)) throw new PlannerInputException("담당자와 작업명을 입력하세요.");
            var a = ParseOptionalTime(from); var b = ParseOptionalTime(to);
            if (!a.HasValue || !b.HasValue || a >= b) throw new PlannerInputException("종료 시각은 시작 시각보다 늦어야 합니다.");
            var start = day.Date + a.Value; var end = day.Date + b.Value;
            var hit = WorkConflicts(Events, worker, start, end).FirstOrDefault();
            if (hit != null) throw new PlannerInputException(worker.Trim() + " · " + (start > hit.Start ? start : hit.Start).ToString("HH:mm") + "–" +
                (end < hit.End ? end : hit.End).ToString("HH:mm") + " 중복 · " + hit.Title);
            Save(new PlannerAppointment { Worker = worker.Trim(), Title = job.Trim(), Day = DayKey(day), StartsAt = from.Trim(), EndsAt = to.Trim(),
                Category = WorkCategory.Schedule, Activity = DesignActivity.SiteCrew });
        }
    }
}
