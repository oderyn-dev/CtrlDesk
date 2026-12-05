using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CtrlDesk
{
    public sealed class PlannerDocument
    {
        public PlannerAppointment[] Appointments { get; set; }
        public PlannerTask[] Tasks { get; set; }
        public MeetingRecord[] Meetings { get; set; }
        public Dictionary<string,string> DeviceReceipts { get; set; }
        public DeletedPlannerItem[] DeletedItems { get; set; }
        // Colour picked for an appointment series or a task, by id. Kept beside the items so every edit keeps it.
        public Dictionary<string, string> Colors { get; set; }
    }

    public sealed class PlannerAppointment
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Day { get; set; }
        public bool WeekOnly { get; set; }
        public string StartsAt { get; set; }
        public string TimeZoneId { get; set; }
        public string EndsAt { get; set; }
        public string Place { get; set; }
        public string Notes { get; set; }
        public WorkCategory Category { get; set; }
        private DesignActivity activity;
        public DesignActivity Activity
        {
            get { return activity; }
            set { activity = WorkClassification.StoredActivity(value); }
        }
        public string Repeat { get; set; }
        public string RepeatUntil { get; set; }
        public string EndDay { get; set; }
        public string[] ExcludedDays { get; set; }
        public bool SourcePrivate { get; set; }
        public bool ShowAsFree { get; set; }
        internal PlannerAppointment Copy() { return (PlannerAppointment)MemberwiseClone(); }

        internal CalendarEntry ToEntry()
        {
            var day = PlannerStore.ParseDay(Day);
            var startsAt = PlannerStore.ParseOptionalTime(StartsAt);
            var endsAt = PlannerStore.ParseOptionalTime(EndsAt);
            if (!startsAt.HasValue && endsAt.HasValue)
                throw new PlannerInputException("종료 시각과 함께 시작 시각을 입력하세요.");
            var start = day + (startsAt ?? TimeSpan.Zero);
            var last = String.IsNullOrEmpty(EndDay) ? day : PlannerStore.ParseDay(EndDay);
            if (last < day) throw new PlannerInputException("종료일이 시작일보다 빠릅니다.");
            var end = startsAt.HasValue ? last + (endsAt ?? startsAt.Value) : last.AddDays(1);
            if (end < start)
                end = end.AddDays(1);
            var entry = new CalendarEntry
            {
                Id = Id, Title = Title, Calendar = "내 일정", Start = start, End = end,
                TimeZoneId = startsAt.HasValue && !WeekOnly && !String.IsNullOrEmpty(TimeZoneId) ? TimeZoneId : null,
                AllDay = !startsAt.HasValue, IsLocal = true, WeekOnly = WeekOnly, Location = Place, Description = Notes,
                Category = WorkClassification.ForTitle(Title, Category), Activity = WorkClassification.ActivityFor(Title, Activity),
                ShowAsFree = ShowAsFree, SourcePrivate = SourcePrivate
            };
            AppointmentTime.Validate(entry);
            return entry;
        }
    }

    public sealed class PlannerTask
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string DueDay { get; set; }
        public string PlannedDay { get; set; }
        public string DeviceVersion { get; set; }
        internal PlannerTask Copy() { return (PlannerTask)MemberwiseClone(); }
        public bool WeekOnly { get; set; }
        public string DueTime { get; set; }
        public string Notes { get; set; }
        public bool Done { get; set; }
        public WorkCategory Category { get; set; }
        private DesignActivity activity;
        public DesignActivity Activity
        {
            get { return activity; }
            set { activity = WorkClassification.StoredActivity(value); }
        }

        internal TodoEntry ToEntry()
        {
            var due = String.IsNullOrEmpty(DueDay) ? (DateTime?)null : PlannerStore.ParseDay(DueDay);
            var time = PlannerStore.ParseOptionalTime(DueTime);
            if (time.HasValue && !due.HasValue)
                throw new PlannerInputException("마감 시각과 함께 날짜를 선택하세요.");
            return new TodoEntry
            {
                Id = Id, Title = Title, Due = due, DueTime = time, Description = Notes, Completed = Done, WeekOnly = WeekOnly,
                DeviceVersion = DeviceVersion,
                Planned = String.IsNullOrWhiteSpace(PlannedDay) ? (DateTime?)null : PlannerStore.ParseDay(PlannedDay),
                Category = WorkClassification.ForTitle(Title, Category, true), Activity = WorkClassification.ActivityFor(Title, Activity)
            };
        }
    }

    internal sealed class PlannerInputException : Exception
    {
        internal PlannerInputException(string message) : base(message) { }
    }
}
