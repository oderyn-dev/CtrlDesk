using System;
using System.Collections.Generic;
using System.Linq;

namespace WorkCalendar
{
    public sealed class DeletedPlannerItem
    {
        public string Token { get; set; }
        public long RemovedUtcTicks { get; set; }
        public string Day { get; set; }
        public RepeatScope Scope { get; set; }
        public PlannerAppointment Appointment { get; set; }
        public PlannerTask Task { get; set; }
        public MeetingRecord[] Minutes { get; set; }
        public string Color { get; set; }

        internal string Title { get { return Task != null ? Task.Title : Appointment.Title; } }

        internal string Caption
        {
            get
            {
                var kind = Task != null ? "할 일" : Scope == RepeatScope.One ? "이번 회차" :
                    Scope == RepeatScope.Following ? "이후 회차" : RecurringPlan.IsRepeating(Appointment.Repeat) ? "반복 전체" : "일정";
                var time = Task != null ? Task.DueTime : Appointment.StartsAt;
                return String.Join(" · ", new[] { kind, ((Day ?? "").Replace('-', '.') + " " + time).Trim(),
                    Minutes != null && Minutes.Length > 0 ? "회의록" : null }.Where(s => !String.IsNullOrEmpty(s)));
            }
        }

        internal bool CoversMeeting(string eventId, string day)
        {
            if (Appointment == null || RecurringPlan.SeriesId(eventId) != Appointment.Id) return false;
            if (Scope == RepeatScope.All) return true;
            // The occurrence ID stays stable even on older minutes whose stored date is missing.
            var prefix = Appointment.Id + "@";
            if (eventId.StartsWith(prefix, StringComparison.Ordinal) && eventId.Length == prefix.Length + 8)
                return Scope == RepeatScope.One ? eventId.Substring(prefix.Length) == Day.Replace("-", "") :
                    String.CompareOrdinal(eventId.Substring(prefix.Length), Day.Replace("-", "")) >= 0;
            return !String.IsNullOrEmpty(day) && (Scope == RepeatScope.One ? day == Day : String.CompareOrdinal(day, Day) >= 0);
        }
    }

    internal sealed partial class PlannerStore
    {
        private static IEnumerable<DeletedPlannerItem> Recent(DeletedPlannerItem[] items)
        {
            long cutoff = DateTime.UtcNow.AddDays(-30).Ticks;
            return (items ?? new DeletedPlannerItem[0]).Where(r => r != null && r.RemovedUtcTicks >= cutoff &&
                r.RemovedUtcTicks <= DateTime.MaxValue.Ticks && !String.IsNullOrEmpty(r.Token) &&
                (r.Task != null) != (r.Appointment != null) && (r.Appointment == null || !String.IsNullOrEmpty(r.Day)));
        }

        internal DeletedPlannerItem[] RecentlyDeleted(CalendarAudience view)
        {
            return Recent(document.DeletedItems).Where(r => VisibleDeletion(r, view))
                .OrderByDescending(r => r.RemovedUtcTicks).ToArray();
        }

        internal bool HasRecentlyDeleted(CalendarAudience view)
        {
            return Recent(document.DeletedItems).Any(r => VisibleDeletion(r, view));
        }

        private bool VisibleDeletion(DeletedPlannerItem row, CalendarAudience view)
        {
            if (view == CalendarAudience.All) return true;
            if (row.Task != null)
                return CalendarVisibility.Includes(view, WorkClassification.ActivityFor(row.Task.Title, row.Task.Activity));
            var original = row.Appointment;
            var active = Appointment(original.Id);
            return IncludesDeletedAppointment(view, original) && (active == null || IncludesDeletedAppointment(view, active));
        }

        private static bool IncludesDeletedAppointment(CalendarAudience view, PlannerAppointment value)
        {
            return value.SourcePrivate ? view == CalendarAudience.Life :
                CalendarVisibility.Includes(view, WorkClassification.ActivityFor(value.Title, value.Activity));
        }

        private void CommitDeletion(PlannerDocument next, DeletedPlannerItem record)
        {
            record.Token = Guid.NewGuid().ToString("N");
            record.RemovedUtcTicks = DateTime.UtcNow.Ticks;
            next.DeletedItems = Recent(document.DeletedItems).Concat(new[] { record }).ToArray();
            if (record.Appointment != null)
            {
                record.Minutes = Meetings.Where(m => record.CoversMeeting(m.EventId, m.Day)).ToArray();
                next.Meetings = Meetings.Except(record.Minutes).ToArray();
            }
            if (record.Task != null || record.Scope == RepeatScope.All)
            {
                var id = record.Task != null ? record.Task.Id : record.Appointment.Id;
                var colors = new Dictionary<string, string>(document.Colors);
                string color;
                if (colors.TryGetValue(id, out color)) { record.Color = color; colors.Remove(id); }
                next.Colors = colors;
            }
            Commit(next);
        }

        private void CheckMeetingDate(string id, string day)
        {
            if (Recent(document.DeletedItems).Any(r => r.CoversMeeting(id, day)))
                throw new PlannerInputException("삭제된 회의입니다. 되돌리기에서 회의를 복구한 뒤 다시 열어 주세요.");
            var local = Appointment(id);
            if (local == null) return;
            var moved = RecurringPlan.IsRepeating(local.Repeat)
                ? id != local.Id && ((local.ExcludedDays ?? new string[0]).Contains(day) || !ScheduledOn(local, ParseDay(day)))
                : day != local.Day;
            if (moved) throw new PlannerInputException("날짜가 바뀐 회의입니다. 새 날짜에서 회의록을 다시 열어 주세요.");
        }

        internal bool RestoreDeleted(string token, CalendarAudience view)
        {
            var record = RecentlyDeleted(view).FirstOrDefault(r => r.Token == token);
            if (record == null) return false;
            var next = new PlannerDocument { Appointments = document.Appointments, Tasks = document.Tasks,
                DeletedItems = Recent(document.DeletedItems).Where(r => r.Token != token).ToArray() };
            if (record.Task != null)
            {
                if (Task(record.Task.Id) != null) throw new PlannerInputException("같은 할 일이 이미 있습니다. 기존 할 일을 확인하세요.");
                record.Task.ToEntry();
                next.Tasks = document.Tasks.Concat(new[] { record.Task }).ToArray();
            }
            else
            {
                var restored = RestoreAppointment(record);
                restored.ToEntry();
                next.Appointments = document.Appointments.Where(a => a.Id != restored.Id).Concat(new[] { restored }).ToArray();
                var saved = (record.Minutes ?? new MeetingRecord[0]).ToDictionary(m => m.EventId);
                foreach (var note in Meetings)
                {
                    MeetingRecord old;
                    if (!saved.TryGetValue(note.EventId, out old)) continue;
                    if (!String.Equals(CloudJson.Write(old), CloudJson.Write(note), StringComparison.Ordinal))
                        throw new PlannerInputException("같은 회의의 기록이 이미 변경됐습니다. 기존 회의록을 확인하세요.");
                    saved.Remove(note.EventId);
                }
                next.Meetings = Meetings.Concat(saved.Values).ToArray();
            }
            var id = record.Task == null ? record.Appointment.Id : record.Task.Id;
            if (!String.IsNullOrEmpty(record.Color) && !document.Colors.ContainsKey(id))
            {
                next.Colors = new Dictionary<string, string>(document.Colors);
                next.Colors.Add(id, record.Color);
            }
            Commit(next);
            return true;
        }

        private PlannerAppointment RestoreAppointment(DeletedPlannerItem row)
        {
            var original = row.Appointment;
            var current = Appointment(original.Id);
            if (row.Scope == RepeatScope.All)
            {
                if (current != null) throw new PlannerInputException("같은 일정이 이미 있습니다. 기존 일정을 확인하세요.");
                return original;
            }
            if (current == null) throw new PlannerInputException("반복 일정 전체를 먼저 복구하세요.");
            if (current.Day != original.Day || current.Repeat != original.Repeat || current.Title != original.Title ||
                current.TimeZoneId != original.TimeZoneId || current.StartsAt != original.StartsAt || current.EndsAt != original.EndsAt || current.EndDay != original.EndDay ||
                current.WeekOnly != original.WeekOnly)
                throw new PlannerInputException("반복 일정이 변경되어 복구할 수 없습니다. 현재 일정의 날짜와 시간을 확인하세요.");
            var restored = current.Copy();
            var excluded = current.ExcludedDays ?? new string[0];
            var day = ParseDay(row.Day);
            if (row.Scope == RepeatScope.One)
            {
                if (!excluded.Contains(row.Day) || !ScheduledOn(current, day))
                    throw new PlannerInputException("반복 범위가 바뀌었습니다. 이후 회차를 지웠다면 그 범위를 먼저 복구하세요.");
                restored.ExcludedDays = excluded.Where(d => d != row.Day).ToArray();
            }
            else
            {
                if (current.RepeatUntil != DayKey(day.AddDays(-1)))
                    throw new PlannerInputException("반복 종료일이 바뀌었습니다. 먼저 삭제한 다른 범위를 확인하세요.");
                restored.RepeatUntil = original.RepeatUntil;
                restored.ExcludedDays = excluded.Concat((original.ExcludedDays ?? new string[0])
                    .Where(d => String.CompareOrdinal(d, row.Day) >= 0)).Distinct().ToArray();
            }
            return restored;
        }

        private static bool ScheduledOn(PlannerAppointment series, DateTime day)
        {
            DateTime? until = String.IsNullOrWhiteSpace(series.RepeatUntil) ? (DateTime?)null : ParseDay(series.RepeatUntil);
            return RecurringPlan.Days(ParseDay(series.Day), series.Repeat, until, day.Date, day.Date).Any();
        }
    }
}
