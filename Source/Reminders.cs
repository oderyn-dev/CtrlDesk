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

        public long LastCheckUtc { get; set; }
        public long LastGoogleCheckUtc { get; set; }
        public ReminderReceipt[] Receipts { get; set; }

        public ReminderSettings() { Lead = 10; Briefing = true; Receipts = new ReminderReceipt[0]; }
        internal ReminderSettings Copy() { return (ReminderSettings)MemberwiseClone(); }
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
            var start = item.Start.Kind == DateTimeKind.Unspecified ? item.Start : item.Start.ToUniversalTime();
            return CalendarSource.KeyFor("alarm", (item.Id ?? item.Title ?? "") + "|" + start.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture));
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

        internal static IEnumerable<ReceivedReminder> Candidates(IEnumerable<CalendarEntry> items, DateTime first, DateTime until, CalendarAudience view)
        {
            var seen = new HashSet<string>();
            foreach (var item in items.Where(e => Timed(e) && e.Start >= first && e.Start <= until).OrderBy(e => e.Start))
            {
                var visible = ForNotification(item, view);
                if (visible == null) continue;
                var key = Key(item);
                if (seen.Add(key)) yield return new ReceivedReminder(key, visible, 0,
                    item.SubscriptionKey != null && item.SubscriptionKey.StartsWith("google-", StringComparison.Ordinal));
            }
        }

        internal static CalendarEntry[] Due(IEnumerable<CalendarEntry> items, DateTime now, int lead,
            ICollection<string> announced, CalendarAudience view = CalendarAudience.All)
        {
            if (lead <= 0) return new CalendarEntry[0];
            var result = new List<CalendarEntry>();
            foreach (var row in Candidates(items, now - Late, now.AddMinutes(lead), view))
            {
                if (announced.Contains(row.Key)) continue;
                announced.Add(row.Key); result.Add(row.Entry);
            }
            return result.ToArray();
        }

        internal static string Message(CalendarEntry[] due, DateTime now)
        {
            var lines = new List<string>();
            foreach (var item in due.Take(3))
            {
                var minutes = (int)Math.Ceiling((item.Start - now).TotalMinutes);
                var when = minutes > 0 ? minutes + "분 후" : minutes >= -1 ? "지금" :
                    minutes > -60 ? (-minutes) + "분 전" : "지난 일정";
                lines.Add(item.Start.ToString(item.Start.Date == now.Date ? "HH:mm" : "M/d HH:mm", CultureInfo.InvariantCulture) + " " + item.Title + " · " +
                    when + (String.IsNullOrWhiteSpace(item.Location) ? "" : " @" + item.Location.Trim()));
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
    internal sealed partial class ReminderClock : IDisposable
    {
        private readonly string path;
        private readonly PlannerStore planner;
        private readonly CloudLibrary cloud;
        private readonly Forms.NotifyIcon tray;
        private readonly Func<CalendarAudience> currentView;
        private readonly DispatcherTimer timer;
        private readonly Func<DateTimeOffset> clock;
        private readonly Action<string,string> notify;
        private ReminderSettings settings;
        private bool loaded;

        internal ReminderClock(string path, PlannerStore planner, CloudLibrary cloud, Forms.NotifyIcon tray, Func<CalendarAudience> currentView = null,
            Func<DateTimeOffset> clock = null, Action<string,string> notify = null)
        {
            this.path = path;
            this.planner = planner;
            this.cloud = cloud;
            this.tray = tray;
            this.currentView = currentView ?? (() => CalendarAudience.All);
            this.clock = clock ?? (() => DateTimeOffset.Now);
            this.notify = notify;
            settings = new ReminderSettings();
            EnsureLoaded();
            planner.Changed += SourceChanged;
            cloud.Changed += SourceChanged;
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += delegate { Tick(this.clock()); };
        }

        internal ReminderSettings Settings { get { return settings; } }

        internal DateTimeOffset Now { get { return clock(); } }

        internal void Start()
        {
            timer.Start();
            Announce(Now);
            SetNextTick(Now);
        }

        internal Forms.ToolStripMenuItem Menu()
        {
            var root = new Forms.ToolStripMenuItem("일정 알림");
            root.DropDownItems.Add("받은 알림 열기", null, delegate { OpenInbox(); });
            root.DropDownItems.Add(new Forms.ToolStripSeparator());
            foreach (var lead in Reminders.Leads)
            {
                var item = new Forms.ToolStripMenuItem(lead == 0 ? "끄기" : lead + "분 전") { Tag = lead, Checked = settings.Lead == lead };
                item.Click += delegate(object sender, EventArgs e)
                {
                    if (!EnsureLoaded()) { Show("일정 알림", "기존 알림 기록을 읽을 수 없습니다. 잠시 후 다시 시도하세요."); return; }
                    var next = settings.Copy(); next.Lead = (int)((Forms.ToolStripMenuItem)sender).Tag;
                    var now = Now;
                    if (settings.Lead == 0 || next.Lead == 0) next.LastGoogleCheckUtc = next.LastCheckUtc = now.UtcDateTime.Ticks;
                    if (next.Lead == 0)
                        next.Receipts = Receipts(now).Values.Select(r => new ReminderReceipt { Key=r.Key, ChangedUtc=now.UtcDateTime.Ticks, Dismissed=true }).ToArray();
                    if (!TrySave(next)) { Show("일정 알림", "설정을 저장하지 못했습니다. 데이터 폴더를 확인하세요."); return; }
                    if (next.LastCheckUtc == now.UtcDateTime.Ticks) lastGoogleScan = lastScan = next.LastCheckUtc;
                    SourceChanged(this, EventArgs.Empty);
                    foreach (var choice in root.DropDownItems.OfType<Forms.ToolStripMenuItem>().Where(c => c.Tag is int))
                        choice.Checked = (int)choice.Tag == settings.Lead;
                };
                root.DropDownItems.Add(item);
            }
            root.DropDownItems.Add(new Forms.ToolStripSeparator());
            var morning = new Forms.ToolStripMenuItem("아침 요약 알림") { Checked = settings.Briefing };
            morning.Click += delegate
            {
                if (!EnsureLoaded()) { Show("아침 요약", "기존 알림 기록을 읽을 수 없습니다. 잠시 후 다시 시도하세요."); return; }
                var next = settings.Copy(); next.Briefing = !settings.Briefing;
                if (!TrySave(next)) { Show("아침 요약", "설정을 저장하지 못했습니다. 데이터 폴더를 확인하세요."); return; }
                morning.Checked = settings.Briefing;
            };
            root.DropDownItems.Add(morning);
            root.DropDownItems.Add("오늘 요약 지금 보기", null, delegate { Brief(Now.DateTime); });
            return root;
        }

        private void Tick(DateTimeOffset now)
        {
            if (!EnsureLoaded()) return;
            bool delivered = Announce(now);
            SetNextTick(now);
            if (delivered) return;
            if (inbox != null) inbox.Refresh();
            var day = PlannerStore.DayKey(now.DateTime);
            if (settings.Briefing && now.TimeOfDay >= TimeSpan.FromHours(6) && settings.LastBriefing != day)
            {
                var next = settings.Copy(); next.LastBriefing = day;
                if (TrySave(next)) Brief(now.DateTime);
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

        private void Brief(DateTime now)
        {
            var view = currentView();
            Show("오늘 " + now.ToString("M/d", CultureInfo.InvariantCulture) + "(" + AssistantContext.Weekday(now) + ")",
                Reminders.Briefing(Events(now, now), VisibleTasks(view), now, view));
        }

        private void Show(string title, string text, bool agenda = false)
        {
            tray.BalloonTipTitle = agenda ? AgendaBalloon : "";
            if (notify != null) { notify(title, text); return; }
            if (!tray.Visible) return;
            tray.ShowBalloonTip(10000, title.Length > 60 ? title.Substring(0, 59) + "…" : title, text, Forms.ToolTipIcon.Info);
        }

        private static ReminderSettings Load(string path)
        {
            ReminderSettings settings;
            try { settings = CloudJson.Read<ReminderSettings>(File.ReadAllText(path)); }
            catch (FileNotFoundException) { return new ReminderSettings(); }
            catch (DirectoryNotFoundException) { return new ReminderSettings(); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (ArgumentException) { return null; }
            if (settings == null) return null;
            if (Array.IndexOf(Reminders.Leads, settings.Lead) < 0) settings.Lead = 10;
            settings.Receipts = settings.Receipts ?? new ReminderReceipt[0];
            if (settings.LastCheckUtc < 0 || settings.LastCheckUtc > DateTime.MaxValue.Ticks) settings.LastCheckUtc = 0;
            return settings;
        }

        internal bool EnsureLoaded()
        {
            if (loaded) return true;
            var previous = Load(path);
            if (previous == null) return false;
            settings = previous; lastScan = previous.LastCheckUtc;
            lastGoogleScan = previous.LastGoogleCheckUtc > 0 && previous.LastGoogleCheckUtc <= DateTime.MaxValue.Ticks
                ? previous.LastGoogleCheckUtc : lastScan;
            loaded = true;
            return true;
        }

        private bool TrySave(ReminderSettings next)
        {
            try { LocalFile.Write(path, next); settings = next; return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public void Dispose()
        {
            timer.Stop();
            planner.Changed -= SourceChanged;
            cloud.Changed -= SourceChanged;
            if (inbox != null) inbox.Close();
        }
    }
}
