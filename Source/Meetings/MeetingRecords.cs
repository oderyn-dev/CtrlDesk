using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CtrlDesk
{
    public sealed class MeetingEvidence
    {
        public string FileName { get; set; }
        public string ArchivedPath { get; set; }
        public string Revision { get; set; }
        public string Location { get; set; }
        public int? PdfPage { get; set; }
        public string Digest { get; set; }
        internal MeetingEvidence WithPath(string path)
        {
            var copy = (MeetingEvidence)MemberwiseClone();
            copy.ArchivedPath = path;
            return copy;
        }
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
        public string Agenda { get; set; }
        public string Decisions { get; set; }
        public string NextActions { get; set; }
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
            draft.HasReviewBaseline = true;
            draft.OriginalOwner = Owner;
            draft.OriginalCheckDay = CheckDay;
            draft.OriginalReviewId = LastReviewId;
            return draft;
        }
        internal MeetingRecord Copy() { return (MeetingRecord)MemberwiseClone(); }
    }

    public enum RepeatScope { One, Following, All }

    internal sealed partial class PlannerStore
    {
        internal MeetingRecord[] Meetings { get { return document.Meetings ?? new MeetingRecord[0]; } }

        internal MeetingRecord[] WorkMeetings { get { return WorkMeetingsFor(null); } }
        internal MeetingRecord[] WorkMeetingsFor(IEnumerable<CalendarEntry> external)
        {
            var personal = new HashSet<string>(document.Appointments.Where(a => a.SourcePrivate || CalendarVisibility.Personal(a.Activity)).Select(a => a.Id));
            var local = new HashSet<string>(document.Appointments.Select(a => a.Id));
            var allowed = new HashSet<string>((external ?? new CalendarEntry[0])
                .Where(e => CalendarVisibility.Details(CalendarAudience.Work, e)).Select(e => e.Id));
            if (external != null) personal.UnionWith(external.Where(e => !CalendarVisibility.Details(CalendarAudience.Work, e)).Select(e => e.Id));
            return Meetings.Where(m => {
                if (String.IsNullOrEmpty(m.EventId)) return false;
                var series = RecurringPlan.SeriesId(m.EventId);
                if (personal.Contains(m.EventId) || personal.Contains(series)) return false;
                return local.Contains(m.EventId) || !IsSubscriptionRecord(m.EventId) || allowed.Contains(m.EventId);
            }).ToArray();
        }

        internal static bool IsSubscriptionRecord(string id)
        {
            return id != null && (id.IndexOf('\n') >= 0 || id.StartsWith("ics-", StringComparison.Ordinal));
        }

        internal MeetingRecord Meeting(CalendarEntry entry)
        {
            var found = Meetings.FirstOrDefault(m => m.EventId == entry.Id);
            return (found ?? new MeetingRecord { EventId = entry.Id, Day = DayKey(entry.OccurrenceDay), Title = entry.Title }).ForEditing();
        }

        internal MeetingRecord SaveMinutes(CalendarEntry entry, MeetingRecord original, string agenda, string decisions, string nextActions)
        {
            CheckMeetingDate(entry.Id, DayKey(entry.OccurrenceDay));
            var note = Meeting(entry);
            var updated = note.Copy();
            updated.Agenda = MinutesField(original.Agenda, note.Agenda, agenda);
            updated.Decisions = MinutesField(original.Decisions, note.Decisions, decisions);
            updated.NextActions = MinutesField(original.NextActions, note.NextActions, nextActions);
            if (updated.Agenda == note.Agenda && updated.Decisions == note.Decisions && updated.NextActions == note.NextActions)
                return note;
            updated.Title = entry.Title;
            updated.Day = DayKey(entry.OccurrenceDay);
            Commit(new PlannerDocument { Appointments = document.Appointments, Tasks = document.Tasks,
                Meetings = Meetings.Where(m => m.EventId != entry.Id).Concat(new[] { updated }).ToArray() });
            return updated.ForEditing();
        }

        private static string MinutesField(string original, string current, string entered)
        {
            var text = String.IsNullOrWhiteSpace(entered) ? null : entered.Replace("\r\n", "\n").Replace('\r', '\n');
            if (text == original || text == current) return current;
            if (current != original) throw new PlannerInputException("같은 회의록 항목이 다른 창에서 바뀌었습니다. 작성한 내용을 복사한 뒤 다시 열어 주세요.");
            return text;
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
            CheckMeetingDate(meeting.EventId, meeting.Day);
            title=RequiredTitle(title);
            var deadline=due.HasValue?DayKey(due.Value):null;
            var current = Meetings.FirstOrDefault(m => m.EventId == meeting.EventId) ?? meeting;
            var ids = current.ActionIds ?? new string[0];
            var existing=ids.Select(Task).FirstOrDefault(t=>t!=null && t.Title==title && t.DueDay==deadline);
            if(existing!=null)return existing;
            var action=new PlannerTask {Id=Guid.NewGuid().ToString("N"),Title=title,DueDay=deadline,Category=WorkCategory.Task,
                Activity=WorkClassification.ActivityFor(title,DesignActivity.Automatic)};
            action.ToEntry();
            var updated=current.Copy();
            updated.ActionIds=ids.Concat(new[]{action.Id}).Distinct().ToArray();
            Commit(new PlannerDocument {Appointments=document.Appointments,Tasks=document.Tasks.Concat(new[]{action}).ToArray(),
                Meetings=Meetings.Where(m=>m.EventId!=meeting.EventId).Concat(new[]{updated}).ToArray()});
            meeting.ActionIds=updated.ActionIds;
            return action;
        }

        internal static bool ActiveOccurrence(PlannerAppointment series, DateTime day)
        {
            return RecurringPlan.IsRepeating(series.Repeat) && ScheduledOn(series, day) && !(series.ExcludedDays ?? new string[0]).Contains(DayKey(day));
        }

        internal void EditOccurrence(string id, DateTime occurrence, PlannerAppointment edit, RepeatScope scope)
        {
            var original = Appointment(id);
            if (original == null)
            {
                if (edit == null) return;
                throw new PlannerInputException("일정을 찾을 수 없습니다.");
            }
            var first = ParseDay(original.Day);
            bool recurring = RecurringPlan.IsRepeating(original.Repeat);
            if ((id != original.Id && id != RecurringPlan.OccurrenceId(original.Id, occurrence)) ||
                ((id != original.Id || (recurring && scope != RepeatScope.All)) && !ActiveOccurrence(original, occurrence)))
            {
                if (edit == null) return;
                throw new PlannerInputException("이 회차가 변경됐습니다. 달력에서 다시 열어 주세요.");
            }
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
            if (edit == null)
            {
                var removed = original.Copy();
                if (scope == RepeatScope.One) removed.ExcludedDays = null;
                CommitDeletion(new PlannerDocument { Appointments = saved.ToArray(), Tasks = document.Tasks },
                    new DeletedPlannerItem { Appointment = removed, Scope = scope,
                        Day = scope == RepeatScope.All ? original.Day : key });
                return;
            }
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
            var links = Meetings.Select(m =>
            {
                DateTime day;
                if (RecurringPlan.SeriesId(m.EventId) != original.Id || !DateTime.TryParseExact(m.Day, "yyyy-MM-dd",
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
            if (colors.TryGetValue(original.Id, out color)) colors[edit.Id] = color;
            Commit(new PlannerDocument { Appointments = saved.ToArray(), Tasks = document.Tasks, Meetings = links, Colors = colors });
        }

    }
}
