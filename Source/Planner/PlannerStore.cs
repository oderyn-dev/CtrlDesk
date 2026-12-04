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

    internal sealed partial class PlannerStore
    {
        private readonly string path;
        private PlannerDocument document = new PlannerDocument
        {
            Appointments = new PlannerAppointment[0], Tasks = new PlannerTask[0], Colors = new Dictionary<string, string>()
        };

        internal event EventHandler Changed;
        internal string Problem { get; private set; }
        private CalendarEntry[] templates = new CalendarEntry[0];
        private CalendarEntry[] nearby;
        private DateTime nearbyDay;
        private string nearbyZone;
        private TimeZoneInfo displayedZone;
        private readonly Func<TimeZoneInfo> displayZone;
        internal TimeZoneInfo DisplayZone { get { return displayZone(); } }

        internal void RefreshDisplayZone()
        {
            var current = DisplayZone;
            if (Object.ReferenceEquals(displayedZone, current) || (displayedZone.Id == current.Id && displayedZone.HasSameRules(current))) return;
            displayedZone = current;
            nearby = null;
            Revision++;
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
        internal int Revision { get; private set; }

        // The undated search also covers nearby repeats and every saved one-off appointment.
        internal CalendarEntry[] Events
        {
            get
            {
                var day = DateTime.Today;
                var zone = DisplayZone.Id;
                if (nearby == null || nearbyDay != day || nearbyZone != zone)
                {
                    nearby = ReadEvents(day.AddDays(-120), day.AddDays(400), true);
                    nearbyDay = day;
                    nearbyZone = zone;
                }
                return nearby;
            }
        }
        internal TodoEntry[] Tasks { get; private set; }

        internal PlannerStore(string path) : this(path, () => TimeZoneInfo.Local) { }

        internal PlannerStore(string path, Func<TimeZoneInfo> displayZone)
        {
            this.displayZone = displayZone;
            displayedZone = displayZone();
            this.path = path;
            Tasks = new TodoEntry[0];
            LoadFromDisk();
        }

        internal PlannerAppointment Appointment(string id)
        {
            var series = RecurringPlan.SeriesId(id);
            return document.Appointments.FirstOrDefault(item => item.Id == series);
        }

        internal PlannerTask Task(string id)
        {
            return document.Tasks.FirstOrDefault(item => item.Id == id);
        }

        internal void AddQuickAppointment(DateTime day, string line) { AddQuickAppointment(day,line,DesignActivity.Automatic); }
        internal void AddQuickAppointment(DateTime day, string line,DesignActivity activity)
        {
            var plan = QuickPlan.ForEntry(line, day, true, ref activity);
            if (plan.Repeat == null && plan.Day == day.Date && !plan.WeekOnly && plan.Input.Time.Length == 0 &&
                plan.Input.ExplicitCategory == WorkCategory.Automatic &&
                WorkClassification.ForTitle(plan.Input.Title, WorkCategory.Automatic) == WorkCategory.Schedule)
                plan.Input.ExplicitCategory = WorkCategory.Note;
            SaveQuick(plan, false, activity);
        }

        internal void AddQuickTask(string line) { AddQuickTask(line, DesignActivity.Automatic); }
        internal void AddQuickTask(string line, DesignActivity activity)
        {
            var plan = QuickPlan.ForEntry(line, DateTime.Today, false, ref activity);
            SaveQuick(plan, true, activity);
        }

        private void SaveQuick(QuickPlan plan, bool sidebar,DesignActivity activity)
        {
            var input = plan.Input;
            var category = WorkClassification.ForTitle(input.Title, input.ExplicitCategory);
            if (plan.Repeat != null && (WorkClassification.IsTask(category) || category == WorkCategory.Note)) category = WorkCategory.Schedule;
            var appointment = plan.Repeat != null || !WorkClassification.IsTask(category) && (!sidebar || plan.Day.HasValue &&
                (category == WorkCategory.Meeting || input.ExplicitCategory == WorkCategory.Schedule ||
                 input.ExplicitCategory == WorkCategory.Note || input.Time.Length > 0));
            var day = plan.Day.HasValue ? DayKey(plan.Day.Value) : null;
            if (appointment)
                Save(new PlannerAppointment { Day = day, StartsAt = input.Time, EndsAt = plan.WeekOnly ? "" : plan.End, Title = input.Title,
                    Place = plan.Location.Length > 0 ? plan.Location : null, Category = category, Activity=activity, WeekOnly = plan.WeekOnly,
                    TimeZoneId=plan.TimeZoneId, Repeat=plan.Repeat });
            else
            {
                if (plan.TimeZoneId != null) throw new PlannerInputException("시간대를 지정할 회의에는 날짜와 시각을 함께 적어 주세요.");
                if (day == null && input.Time.Length > 0)
                    throw new PlannerInputException("시간 앞에 오늘, 내일 또는 다음 주 화요일처럼 날짜를 적어 주세요.");
                Save(new PlannerTask { Title = plan.Location.Length > 0 ? input.Title + " @" + plan.Location : input.Title, DueDay = day, DueTime = input.Time, WeekOnly = plan.WeekOnly, Activity=activity,
                    Category = plan.WeekOnly && plan.LaterWeek ? WorkCategory.NextWeekTask : WorkClassification.ForTitle(input.Title, input.ExplicitCategory, true) });
            }
        }

        internal void RenameMemo(string id, string title)
        {
            var item = Appointment(id);
            if (item == null || item.Category != WorkCategory.Note) throw new PlannerInputException("메모를 찾을 수 없어요.");
            var next = item.Copy();
            next.Title = title;
            Save(next);
        }

        internal void RenameTask(string id, string title)
        {
            var current = Task(id);
            if (current == null)
                throw new PlannerInputException("할 일을 찾을 수 없어요.");
            var next = current.Copy();
            next.Title = title;
            Save(next);
        }

        internal void AssignWorkday(string id, DateTime day)
        {
            var current = Task(id);
            if (current == null) throw new PlannerInputException("할 일을 찾을 수 없습니다.");
            var date = DayKey(day);
            if (current.PlannedDay == date) return;
            var next = current.Copy();
            next.PlannedDay = date;
            Save(next);
        }

        internal void Save(PlannerAppointment item)
        {
            ValidateAppointment(item);
            Commit(new PlannerDocument
            {
                Appointments = document.Appointments.Where(existing => existing.Id != item.Id).Concat(new[] { item }).ToArray(),
                Tasks = document.Tasks
            });
        }

        private static void ValidateAppointment(PlannerAppointment item)
        {
            item.Title = RequiredTitle(item.Title);
            if (String.IsNullOrEmpty(item.Id)) item.Id = Guid.NewGuid().ToString("N");
            item.Id = RecurringPlan.SeriesId(item.Id);
            item.Repeat = item.WeekOnly ? null : RecurringPlan.Normalize(item.Repeat);
            if (item.Repeat == RecurringPlan.MonthEnd)
            {
                var entered = ParseDay(item.Day);
                var first = RecurringPlan.LastOfMonth(entered);
                if (!String.IsNullOrEmpty(item.EndDay))
                    item.EndDay = DayKey(ParseDay(item.EndDay).AddDays((first - entered).Days));
                item.Day = DayKey(first);
            }
            if (String.IsNullOrEmpty(item.Repeat)) { item.Repeat = null; item.RepeatUntil = null; }
            if (String.IsNullOrWhiteSpace(item.RepeatUntil)) item.RepeatUntil = null;
            else if (ParseDay(item.RepeatUntil.Trim()) < ParseDay(item.Day)) throw new PlannerInputException("반복 종료일은 시작일 이후로 입력하세요.");
            else item.RepeatUntil = item.RepeatUntil.Trim();
            var template = item.ToEntry();
            item.TimeZoneId = template.TimeZoneId;
        }

        internal void Save(PlannerTask item)
        {
            item.Title = RequiredTitle(item.Title);
            if (String.IsNullOrEmpty(item.Id)) item.Id = Guid.NewGuid().ToString("N");
            item.ToEntry();
            var updated = document.Tasks.Select(existing => existing.Id == item.Id ? item : existing).ToArray();
            if (!updated.Any(existing => existing.Id == item.Id))
                updated = updated.Concat(new[] { item }).ToArray();
            Commit(new PlannerDocument { Appointments = document.Appointments, Tasks = updated });
        }

        internal void SetDone(string id, bool done)
        {
            var previous = Task(id);
            if (previous == null || previous.Done == done) return;
            var next = previous.Copy();
            next.Done = done;
            Save(next);
        }

        internal void ApplyFieldTasks(PlannerTask[] items)
        {
            var next=document.Tasks.ToList();
            var changed=false;
            foreach(var item in items)
            {
                item.Title=RequiredTitle(item.Title);
                item.ToEntry();
                var i=next.FindIndex(row=>row.Id==item.Id);
                if(i<0){next.Add(item);changed=true;continue;}
                var old=next[i];
                if(old.Done || old.DueDay==item.DueDay) continue;
                next[i]=old.Copy();
                next[i].DueDay=item.DueDay;
                changed=true;
            }
            if(changed) Commit(new PlannerDocument {Appointments=document.Appointments,Tasks=next.ToArray()});
        }

        internal void DeleteAppointment(string id)
        {
            var original = Appointment(id);
            if (original != null) EditOccurrence(original.Id, ParseDay(original.Day), null, RepeatScope.All);
        }

        internal void DeleteTask(string id)
        {
            var original = Task(id);
            if (original == null) return;
            var next = new PlannerDocument { Appointments = document.Appointments,
                Tasks = document.Tasks.Where(item => item.Id != id).ToArray() };
            CommitDeletion(next, new DeletedPlannerItem { Task = original.Copy(), Day = original.DueDay, Scope = RepeatScope.All });
        }

        // Sets or clears (null or empty) the colour of an appointment series or a task.
        internal void SetColor(string id, string color)
        {
            id = RecurringPlan.SeriesId(id);
            if (String.IsNullOrEmpty(id)) return;
            var colors = new Dictionary<string, string>(document.Colors ?? new Dictionary<string, string>());
            if (String.IsNullOrEmpty(color) || Ui.EntryColor(color) == null) colors.Remove(id);
            else colors[id] = color;
            Commit(new PlannerDocument { Appointments = document.Appointments, Tasks = document.Tasks, Colors = colors });
        }

        private PlannerDocument undo;
        internal bool CanUndo { get { return undo != null && Problem == null; } }
        internal void Undo()
        {
            if (!CanUndo) return;
            var restore = undo;
            restore.DeviceReceipts = document.DeviceReceipts;
            StampDeviceTasks(restore);
            WritePlanner(restore);
            undo = null;
            Publish(restore);
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        private void Commit(PlannerDocument next, Action persisted = null)
        {
            if (Problem != null) throw new PlannerInputException(Problem);
            if (next.Colors == null) next.Colors = document.Colors ?? new Dictionary<string, string>();
            if (next.Meetings == null) next.Meetings = Meetings;
            if (next.DeviceReceipts == null) next.DeviceReceipts = document.DeviceReceipts;
            next.DeletedItems = Recent(next.DeletedItems ?? document.DeletedItems).ToArray();
            StampDeviceTasks(next);
            WritePlanner(next);
            if (persisted != null) persisted();
            undo = document;
            Publish(next);
            var changed = Changed;
            if (changed != null) changed(this, EventArgs.Empty);
        }

        internal void Backup(string destination)
        {
            if(Problem!=null)throw new PlannerInputException(Problem);
            if(String.Equals(Path.GetFullPath(destination),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))
                throw new PlannerInputException("백업 사본을 저장할 다른 경로를 선택하세요.");
            LocalFile.Write(destination, TransferSnapshot());
        }

        private void Publish(PlannerDocument next)
        {
            var colors = next.Colors ?? new Dictionary<string, string>();
            var entries = next.Appointments.Select(a => a.ToEntry()).ToArray();
            var tasks = next.Tasks.Reverse().Select(item => item.ToEntry()).OrderBy(item => item.Completed)
                .ThenBy(item => item.Due ?? DateTime.MaxValue).ThenBy(item => item.DueTime).ToArray();
            string color;
            foreach (var item in entries) if (colors.TryGetValue(item.Id, out color)) item.Color = color;
            foreach (var item in tasks) if (colors.TryGetValue(item.Id, out color)) item.Color = color;
            document = next;
            templates = entries;
            nearby = null;
            Tasks = tasks;
            Revision++;
        }

        // Both bounds are local calendar dates and are inclusive.
        internal CalendarEntry[] EventsBetween(DateTime first, DateTime last)
        {
            return ReadEvents(first.Date, last.Date, false);
        }

        private CalendarEntry[] ReadEvents(DateTime first, DateTime last, bool allSingles)
        {
            var result = new List<CalendarEntry>();
            var desktop = DisplayZone;
            var earliest = AppointmentTime.Near(first, -2);
            var latest = AppointmentTime.Near(last, 2);
            if (last < first) return result.ToArray();
            for (int i = 0; i < templates.Length; i++)
            {
                var appointment = document.Appointments[i];
                var entry = templates[i];
                if (entry.WeekOnly || !RecurringPlan.IsRepeating(appointment.Repeat))
                {
                    if (!allSingles && entry.TimeZoneId != null && !entry.InPeriod(earliest, latest)) continue;
                    var shown = AppointmentTime.Project(entry, desktop);
                    if (allSingles || shown.InPeriod(first, last)) result.Add(shown);
                }
                else result.AddRange(Occurrences(appointment, entry, first, last, desktop));
            }
            return result.OrderBy(e => e.Start).ToArray();
        }

        internal IEnumerable<CalendarEntry> SearchFrom(DateTime first, DateTime last)
        {
            var listed = new HashSet<string>();
            var series = new HashSet<string>();
            foreach (var entry in EventsBetween(first, last).Concat(Events))
            {
                if (!listed.Add(entry.Id)) continue;
                series.Add(RecurringPlan.SeriesId(entry.Id));
                yield return entry;
            }
            // A series completed years ago (or starting years ahead) remains discoverable by title.
            for (int i = 0; i < templates.Length; i++)
            {
                var item = document.Appointments[i];
                if (series.Contains(item.Id) || !RecurringPlan.IsRepeating(item.Repeat)) continue;
                var entry = Occurrences(item, templates[i], AppointmentTime.Near(templates[i].Start, -2), new DateTime(9998, 12, 31), DisplayZone).FirstOrDefault();
                if (entry != null) yield return entry;
            }
        }

        internal static IEnumerable<CalendarEntry> Expand(PlannerAppointment item, DateTime today)
        {
            var entry = item.ToEntry();
            if (entry.WeekOnly || !RecurringPlan.IsRepeating(item.Repeat)) return new[] { AppointmentTime.Project(entry, TimeZoneInfo.Local) };
            return Occurrences(item, entry, today.Date.AddDays(-120), today.Date.AddDays(400), TimeZoneInfo.Local);
        }

        private static IEnumerable<CalendarEntry> Occurrences(PlannerAppointment item, CalendarEntry entry, DateTime first, DateTime last, TimeZoneInfo desktop)
        {
            var visibleFirst = first;
            var visibleLast = last;
            if (entry.TimeZoneId != null)
            {
                // A displayed date can fall up to two calendar dates away across the international date line.
                first = AppointmentTime.Near(first, -2);
                last = AppointmentTime.Near(last, 2);
            }
            var start = entry.Start.Date;
            int carryDays = (entry.LastDay - start).Days;
            var earliest = (first - start).Days > carryDays ? first.AddDays(-carryDays) : start;
            DateTime parsed;
            DateTime? until = DateTime.TryParseExact(item.RepeatUntil, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
                ? (DateTime?)parsed : null;
            var excluded = item.ExcludedDays != null && item.ExcludedDays.Length > 0 ? new HashSet<string>(item.ExcludedDays) : null;
            var description = (String.IsNullOrEmpty(entry.Description) ? "" : entry.Description + "\n") + "반복 · " + RecurringPlan.Label(item.Repeat);
            foreach (var date in RecurringPlan.Days(start, item.Repeat, until, earliest, last))
            {
                if (excluded != null && excluded.Contains(DayKey(date))) continue;
                var shift = date - start;
                var row = new CalendarEntry
                {
                    Id = RecurringPlan.OccurrenceId(item.Id, date), Title = entry.Title, Calendar = entry.Calendar,
                    Start = entry.Start + shift, End = shift <= DateTime.MaxValue - entry.End ? entry.End + shift : DateTime.MaxValue,
                    AllDay = entry.AllDay, IsLocal = true, Location = entry.Location, Description = description, Color = entry.Color,
                    Category = entry.Category, Activity = entry.Activity, ShowAsFree = entry.ShowAsFree, SourcePrivate = entry.SourcePrivate, TimeZoneId = entry.TimeZoneId
                };
                var shown = AppointmentTime.Project(row, desktop, true);
                if (shown != null && (entry.TimeZoneId == null || shown.InPeriod(visibleFirst, visibleLast))) yield return shown;
            }
        }

        private static string RequiredTitle(string title)
        {
            if (String.IsNullOrWhiteSpace(title)) throw new PlannerInputException("제목을 입력하세요.");
            return title.Trim();
        }

        internal static DateTime ParseDay(string value)
        {
            DateTime result;
            if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out result) ||
                result.Year < 1900 || result.Year > 9998)
                throw new PlannerInputException("날짜를 선택하거나 YYYY-MM-DD로 입력하세요.");
            return result;
        }

        internal static string DayKey(DateTime value) { return value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        internal static TimeSpan? ParseOptionalTime(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            DateTime time;
            if (!DateTime.TryParseExact(value.Trim(), new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
                throw new PlannerInputException("시간을 09:30 같은 형식으로 입력하세요.");
            return time.TimeOfDay;
        }
    }

    internal sealed class PlannerInputException : Exception
    {
        internal PlannerInputException(string message) : base(message) { }
    }

    // Every settings and data file is saved the same way: write a uniquely named staging file next to the
    // target, flush it to disk, then swap it in with File.Replace so a crash never leaves a half-written file.
    internal static class LocalFile
    {
        internal static void Write<T>(string path, T data)
        {
            WriteText(path, CloudJson.Write(data));
        }

        internal static void WriteText(string path, string text)
        {
            WriteBytes(path, new UTF8Encoding(false).GetBytes(text));
        }

        internal static void WriteBytes(string path, byte[] data, string backup = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var pending = StagingPath(path);
            try
            {
                using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(data, 0, data.Length);
                    output.Flush(true);
                }
                Commit(pending, path, backup);
            }
            finally { Discard(pending); }
        }

        // A unique sibling name, so two saves of the same file never share a staging file.
        internal static string StagingPath(string path)
        {
            return path + "." + Guid.NewGuid().ToString("N") + ".new";
        }

        // Moves a finished staging file over the target, keeping the old target as backup when one is named.
        internal static void Commit(string pending, string path, string backup = null)
        {
            if (File.Exists(path)) File.Replace(pending, path, backup);
            else File.Move(pending, path);
        }

        internal static void Discard(string pending)
        {
            try { if (File.Exists(pending)) File.Delete(pending); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
