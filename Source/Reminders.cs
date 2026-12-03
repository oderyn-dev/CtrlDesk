using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace WorkCalendar
{
    public sealed class ReminderSettings
    {
        public int Lead { get; set; }
        public bool Briefing { get; set; }
        public string LastBriefing { get; set; }

        public ReminderSettings() { Lead = 10; Briefing = true; }
    }

    internal static class Reminders
    {
        internal static readonly int[] Leads = { 0, 5, 10, 15, 30 };
        internal static readonly TimeSpan Late = TimeSpan.FromMinutes(2);

        // A timed appointment or meeting someone has to show up for: not all-day, not "this week", not a memo or a task row.
        internal static bool Timed(CalendarEntry item)
        {
            return item != null && !item.AllDay && !item.WeekOnly && !item.IsTask && !(item.IsLocal && item.Category == WorkCategory.Note);
        }

        internal static string Key(CalendarEntry item)
        {
            return (item.Id ?? item.Title) + "|" + item.Start.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        }

        // Tasks with a due time are announced like appointments, ahead of the deadline.
        internal static IEnumerable<CalendarEntry> Deadlines(IEnumerable<TodoEntry> tasks)
        {
            return tasks.Where(t => !t.Completed && !t.WeekOnly && t.Due.HasValue && t.DueTime.HasValue).Select(t => new CalendarEntry
            {
                Id = "task:" + t.Id, Title = t.Title + " 마감", Calendar = "할 일", Start = t.Due.Value.Date + t.DueTime.Value,
                End = t.Due.Value.Date + t.DueTime.Value, IsLocal = true, Category = WorkCategory.Task, Activity = t.Activity
            });
        }

        // Items starting within the lead time, or that started moments ago because a tick ran late, which were not announced yet.
        private static CalendarEntry ForNotification(CalendarEntry entry, CalendarAudience view)
        {
            if (view == CalendarAudience.All && (entry.SourcePrivate ||
                entry.SubscriptionKey != null && entry.SubscriptionView == SubscriptionView.Unsorted))
                return CalendarVisibility.ForView(entry, CalendarAudience.Work);
            return CalendarVisibility.ForView(entry, view);
        }

        internal static CalendarEntry[] Due(IEnumerable<CalendarEntry> items, DateTime now, int lead,
            ICollection<string> announced, CalendarAudience view = CalendarAudience.All)
        {
            if (lead <= 0) return new CalendarEntry[0];
            var due = new List<CalendarEntry>();
            var cutoff = now.AddMinutes(lead);
            foreach (var item in items.Where(e => Timed(e) && e.Start > now - Late && e.Start <= cutoff).OrderBy(e => e.Start))
            {
                var key = Key(item);
                if (announced.Contains(key)) continue;
                var visible = ForNotification(item, view);
                if (visible == null) continue;
                announced.Add(key);
                due.Add(visible);
            }
            return due.ToArray();
        }

        internal static string Message(CalendarEntry[] due, DateTime now)
        {
            var lines = new List<string>();
            foreach (var item in due.Take(3))
            {
                var minutes = (int)Math.Ceiling((item.Start - now).TotalMinutes);
                lines.Add(item.Start.ToString("HH:mm", CultureInfo.InvariantCulture) + " " + item.Title + " · " +
                    (minutes <= 0 ? "지금" : minutes + "분 후") + (String.IsNullOrWhiteSpace(item.Location) ? "" : " @" + item.Location.Trim()));
            }
            if (due.Length > 3) lines.Add("외 " + (due.Length - 3) + "건");
            return Fit(String.Join("\n", lines));
        }

        internal static string Briefing(IEnumerable<CalendarEntry> events, IEnumerable<TodoEntry> tasks, DateTime now,
            CalendarAudience view = CalendarAudience.All)
        {
            var day = now.Date;
            var appointments = events.Where(e => e != null && e.OccursOn(day) && !e.IsTask && !(e.IsLocal && e.Category == WorkCategory.Note));
            var today = appointments.Select(e => ForNotification(e, view)).Where(e => e != null).OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).ToArray();
            var lines = new List<string>();
            if (today.Length == 0) lines.Add("오늘 일정 없음");
            else
                lines.Add("오늘 일정 " + today.Length + "건 · " + String.Join(", ", today.Take(3).Select(e =>
                    (e.AllDay || e.Start.Date != day ? "종일 " : e.Start.ToString("HH:mm", CultureInfo.InvariantCulture) + " ") + e.Title)) +
                    (today.Length > 3 ? " 외 " + (today.Length - 3) + "건" : ""));
            var open = tasks.Where(t => !t.Completed && t.Due.HasValue).ToArray();
            var dueToday = open.Count(t => !t.WeekOnly && t.Due.Value.Date == day);
            var late = open.Count(t => !t.WeekOnly && t.Due.Value.Date < day);
            if (dueToday > 0 || late > 0)
                lines.Add("오늘 마감 할 일 " + dueToday + "건" + (late > 0 ? " · 마감 지난 할 일 " + late + "건" : ""));
            var free = FreeTime.Find(today, now, TimeSpan.FromHours(1), day + FreeTime.DayEnd);
            if (free.HasValue && free.Value.Date == day)
                lines.Add("가장 빠른 빈 1시간 " + free.Value.ToString("HH:mm", CultureInfo.InvariantCulture));
            return Fit(String.Join("\n", lines));
        }

        // Windows trims notification text; keep it inside the 255-character balloon limit.
        private static string Fit(string text)
        {
            return text.Length <= 250 ? text : text.Substring(0, 249) + "…";
        }
    }

    internal static class FreeTime
    {
        internal static readonly TimeSpan DayStart = new TimeSpan(8, 30, 0), DayEnd = new TimeSpan(17, 30, 0);
        internal static readonly TimeSpan LunchStart = new TimeSpan(12, 0, 0), LunchEnd = new TimeSpan(13, 0, 0);
        private static readonly TimeSpan Assumed = TimeSpan.FromHours(1);

        // The earliest weekday slot of the given length, inside working hours and outside lunch, that overlaps no timed
        // appointment. Without a deadline it looks two weeks ahead.
        internal static DateTime? Find(IEnumerable<CalendarEntry> events, DateTime from, TimeSpan length, DateTime? deadline)
        {
            if (length <= TimeSpan.Zero || length > DayEnd - DayStart) return null;
            var busy = events.Where(e => !e.ShowAsFree && (Reminders.Timed(e) || e.AllDay && !e.WeekOnly && !e.IsTask &&
                (e.SubscriptionKey != null || e.Category != WorkCategory.Note && e.Activity == DesignActivity.Commission))).Select(e => new Busy { Start = e.Start, End = e.End > e.Start ? e.End : e.Start + Assumed })
                .Where(b => b.End > from).OrderBy(b => b.Start).ToArray();
            var last = deadline ?? from.Date.AddDays(14) + DayEnd;
            var start = RoundUp(from);
            for (var day = start.Date; day <= last.Date; day = day.AddDays(1))
            {
                if (day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday) continue;
                var cursor = day + DayStart;
                if (cursor < start) cursor = start;
                while (cursor + length <= day + DayEnd && cursor + length <= last)
                {
                    var end = cursor + length;
                    if (cursor < day + LunchEnd && end > day + LunchStart) { cursor = day + LunchEnd; continue; }
                    var clash = busy.FirstOrDefault(b => b.Start < end && b.End > cursor);
                    if (clash == null) return cursor;
                    cursor = RoundUp(clash.End);
                }
            }
            return null;
        }

        internal static DateTime RoundUp(DateTime value)
        {
            var minutes = Math.Ceiling((value - value.Date).TotalMinutes / 30) * 30;
            return value.Date.AddMinutes(minutes);
        }

        private sealed class Busy
        {
            internal DateTime Start, End;
        }
    }

    // Shows a Windows notification shortly before appointments and task deadlines, and a short summary each morning.
    internal sealed class ReminderClock : IDisposable
    {
        private readonly string path;
        private readonly PlannerStore planner;
        private readonly CloudLibrary cloud;
        private readonly Forms.NotifyIcon tray;
        private readonly Func<CalendarAudience> currentView;
        private readonly DispatcherTimer timer;
        private readonly HashSet<string> announced = new HashSet<string>();
        private readonly ReminderSettings settings;

        internal ReminderClock(string path, PlannerStore planner, CloudLibrary cloud, Forms.NotifyIcon tray, Func<CalendarAudience> currentView = null)
        {
            this.path = path;
            this.planner = planner;
            this.cloud = cloud;
            this.tray = tray;
            this.currentView = currentView ?? (() => CalendarAudience.All);
            settings = Load(path);
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += delegate { Tick(DateTime.Now); };
        }

        internal ReminderSettings Settings { get { return settings; } }

        internal void Start()
        {
            timer.Start();
            Announce(DateTime.Now);
        }

        internal Forms.ToolStripMenuItem Menu()
        {
            var root = new Forms.ToolStripMenuItem("일정 알림");
            foreach (var lead in Reminders.Leads)
            {
                var item = new Forms.ToolStripMenuItem(lead == 0 ? "끄기" : lead + "분 전") { Tag = lead, Checked = settings.Lead == lead };
                item.Click += delegate(object sender, EventArgs e)
                {
                    settings.Lead = (int)((Forms.ToolStripMenuItem)sender).Tag;
                    Save();
                    foreach (var choice in root.DropDownItems.OfType<Forms.ToolStripMenuItem>().Where(c => c.Tag is int))
                        choice.Checked = (int)choice.Tag == settings.Lead;
                };
                root.DropDownItems.Add(item);
            }
            root.DropDownItems.Add(new Forms.ToolStripSeparator());
            var morning = new Forms.ToolStripMenuItem("아침 요약 알림") { Checked = settings.Briefing };
            morning.Click += delegate
            {
                settings.Briefing = !settings.Briefing;
                morning.Checked = settings.Briefing;
                Save();
            };
            root.DropDownItems.Add(morning);
            root.DropDownItems.Add("오늘 요약 지금 보기", null, delegate { Brief(DateTime.Now); });
            return root;
        }

        private void Tick(DateTime now)
        {
            Announce(now);
            if (settings.Briefing && now.TimeOfDay >= new TimeSpan(6, 0, 0) && settings.LastBriefing != PlannerStore.DayKey(now))
            {
                settings.LastBriefing = PlannerStore.DayKey(now);
                Save();
                Brief(now);
            }
        }

        private IEnumerable<CalendarEntry> Events(DateTime first, DateTime last)
        {
            return planner.EventsBetween(first, last).Concat(cloud.Events ?? new CalendarEntry[0]);
        }

        private IEnumerable<TodoEntry> VisibleTasks(CalendarAudience view)
        {
            return planner.Tasks.Where(t => CalendarVisibility.Includes(view, t.Activity));
        }

        private void Announce(DateTime now)
        {
            var view = currentView();
            if (settings.Lead <= 0) return;
            var due = Reminders.Due(Events(now - Reminders.Late, now.AddMinutes(settings.Lead)).Concat(Reminders.Deadlines(VisibleTasks(view))), now, settings.Lead, announced, view);
            if (due.Length == 0) return;
            Show(due.Length == 1 ? "곧 시작 · " + due[0].Title : "곧 시작하는 일정 " + due.Length + "건", Reminders.Message(due, now));
        }

        private void Brief(DateTime now)
        {
            var view = currentView();
            Show("오늘 " + now.ToString("M/d", CultureInfo.InvariantCulture) + "(" + AssistantContext.Weekday(now) + ")",
                Reminders.Briefing(Events(now, now), VisibleTasks(view), now, view));
        }

        private void Show(string title, string text)
        {
            if (!tray.Visible) return;
            tray.ShowBalloonTip(10000, title.Length > 60 ? title.Substring(0, 59) + "…" : title, text, Forms.ToolTipIcon.Info);
        }

        private static ReminderSettings Load(string path)
        {
            var settings = new ReminderSettings();
            try
            {
                if (File.Exists(path)) settings = CloudJson.Read<ReminderSettings>(File.ReadAllText(path)) ?? settings;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidOperationException) { }
            catch (ArgumentException) { }
            if (Array.IndexOf(Reminders.Leads, settings.Lead) < 0) settings.Lead = 10;
            return settings;
        }

        private void Save()
        {
            try { LocalFile.Write(path, settings); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Dispose()
        {
            timer.Stop();
        }
    }
}
