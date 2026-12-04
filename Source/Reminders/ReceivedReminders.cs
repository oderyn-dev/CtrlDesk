using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CtrlDesk
{
    // Persist only an opaque occurrence key and its acknowledgement times, never display text.
    public sealed class ReminderReceipt
    {
        public string Key { get; set; }
        public long ChangedUtc { get; set; }
        public long SnoozeUntilUtc { get; set; }
        public bool Dismissed { get; set; }
    }

    internal sealed class ReceivedReminder
    {
        internal readonly string Key;
        internal readonly CalendarEntry Entry;
        internal readonly long SnoozeUntilUtc;
        internal readonly bool Google;
        internal ReceivedReminder(string key, CalendarEntry visible, long snoozeUntil = 0, bool google = false)
        { Key = key; Entry = visible; SnoozeUntilUtc = snoozeUntil; Google = google; }
    }

    internal sealed partial class ReminderClock
    {
        private static readonly TimeSpan CatchUp = TimeSpan.FromDays(1);
        private static readonly TimeSpan KeepReceipts = TimeSpan.FromDays(2);
        private static readonly TimeSpan CheckpointInterval = TimeSpan.FromMinutes(15);
        internal const string AgendaBalloon = "CtrlDesk 일정 알림";
        private long lastScan, lastGoogleScan;
        private DateTime? lastGoogleSync;
        private ReminderInboxWindow inbox;
        internal event EventHandler Changed;

        private ReceivedReminder[] Candidates(DateTimeOffset now)
        {
            var wall = now.DateTime;
            var first = wall - KeepReceipts;
            var last = wall + CatchUp;
            var view = currentView();
            return Reminders.Candidates(Events(first,last).Concat(Reminders.Deadlines(VisibleTasks(view))), first, last, view).ToArray();
        }

        private Dictionary<string, ReminderReceipt> Receipts(DateTimeOffset now)
        {
            long oldest = (now.UtcDateTime - KeepReceipts).Ticks;
            return settings.Receipts.Where(r => r != null && !String.IsNullOrEmpty(r.Key) && r.ChangedUtc >= oldest &&
                r.ChangedUtc <= DateTime.MaxValue.Ticks && r.SnoozeUntilUtc >= 0 && r.SnoozeUntilUtc <= DateTime.MaxValue.Ticks)
                .GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.ChangedUtc).First());
        }

        internal ReceivedReminder[] Inbox(DateTimeOffset now)
        {
            if (!EnsureLoaded() || settings.Lead == 0) return new ReceivedReminder[0];
            var receipts = Receipts(now);
            var rows = new List<ReceivedReminder>();
            foreach (var candidate in Candidates(now))
            {
                ReminderReceipt receipt;
                if (receipts.TryGetValue(candidate.Key, out receipt) && !receipt.Dismissed &&
                    Math.Max(receipt.ChangedUtc, receipt.SnoozeUntilUtc) >= now.UtcDateTime.Ticks - CatchUp.Ticks)
                    rows.Add(new ReceivedReminder(candidate.Key, candidate.Entry, receipt.SnoozeUntilUtc));
            }
            return rows.OrderBy(r => r.SnoozeUntilUtc > 0).ThenBy(r => r.Entry.Start).ToArray();
        }

        // Both the left boundary and the requested delay use elapsed time across restart or travel.
        // The calendar itself supplies the appointment times in the current local wall clock.
        internal bool Announce(DateTimeOffset now)
        {
            if (!EnsureLoaded() || settings.Lead <= 0 || (notify == null && !tray.Visible)) return false;
            var utc = now.UtcDateTime.Ticks;
            if (lastScan <= 0) lastScan = utc;
            if (lastGoogleScan <= 0) lastGoogleScan = lastScan;
            var from = ScanFrom(now, lastScan);
            var googleFrom = ScanFrom(now, lastGoogleScan);
            bool synced = cloud.Google.Connected && cloud.Google.SyncedAt.HasValue && cloud.Google.SyncedAt != lastGoogleSync;
            bool advanceGoogle = !cloud.Google.Connected || synced;
            var until = now.DateTime.AddMinutes(settings.Lead);
            var receipts = Receipts(now);
            var due = new List<CalendarEntry>();
            int repeated = 0;
            foreach (var row in Candidates(now))
            {
                ReminderReceipt receipt;
                if (receipts.TryGetValue(row.Key, out receipt))
                {
                    if (receipt.Dismissed || receipt.SnoozeUntilUtc < utc - CatchUp.Ticks || receipt.SnoozeUntilUtc == 0 || receipt.SnoozeUntilUtc > utc) continue;
                    repeated++;
                }
                else
                {
                    var left = row.Google ? googleFrom : from;
                    if (row.Entry.StartUtc.HasValue)
                    {
                        var since = now.UtcDateTime - (now.DateTime - left);
                        if (row.Entry.StartUtc.Value < since || row.Entry.StartUtc.Value > now.UtcDateTime.AddMinutes(settings.Lead)) continue;
                    }
                    else if (row.Entry.Start < left || row.Entry.Start > until) continue;
                }
                receipts[row.Key] = new ReminderReceipt { Key = row.Key, ChangedUtc = utc };
                due.Add(row.Entry);
            }
            if (due.Count > 0 || synced || receipts.Count != settings.Receipts.Length || settings.LastCheckUtc <= 0 ||
                Math.Abs(utc - settings.LastCheckUtc) >= CheckpointInterval.Ticks)
            {
                var next = settings.Copy();
                next.Receipts = receipts.Values.ToArray();
                next.LastCheckUtc = utc;
                next.LastGoogleCheckUtc = advanceGoogle ? utc : lastGoogleScan;
                if (!TrySave(next)) return false;
            }
            lastScan = utc;
            if (advanceGoogle) { lastGoogleScan = utc; lastGoogleSync = cloud.Google.SyncedAt; }
            if (due.Count == 0) return false;
            var missed = due.All(e => e.StartUtc.HasValue ? e.StartUtc.Value < now.UtcDateTime - Reminders.Late : e.Start < now.DateTime - Reminders.Late);
            var title = repeated == due.Count ? "다시 알림" : missed ? "놓친 알림" : "일정 알림";
            title += due.Count == 1 ? " · " + due[0].Title : " " + due.Count + "건";
            Show(title, Reminders.Message(due.ToArray(), now.DateTime, now.UtcDateTime), true);
            SourceChanged(this, EventArgs.Empty);
            return true;
        }

        private static DateTime ScanFrom(DateTimeOffset now, long previous)
        {
            var elapsed = Math.Max(Reminders.Late.Ticks, Math.Min(CatchUp.Ticks, now.UtcDateTime.Ticks - previous));
            return now.DateTime.AddTicks(-elapsed);
        }

        internal bool ChangeReminder(string key, bool snooze, DateTimeOffset now)
        {
            if (!EnsureLoaded()) throw new IOException("기존 알림 기록을 읽을 수 없습니다.");
            var row = Inbox(now).FirstOrDefault(r => r.Key == key);
            if (row == null || (snooze && row.SnoozeUntilUtc != 0)) return false;
            var receipts = Receipts(now);
            receipts[key] = new ReminderReceipt { Key = key, ChangedUtc = now.UtcDateTime.Ticks, Dismissed = !snooze,
                SnoozeUntilUtc = snooze ? now.UtcDateTime.AddMinutes(10).Ticks : 0 };
            var next = settings.Copy();
            next.Receipts = receipts.Values.ToArray();
            // Persist before updating the window. A locked file leaves the original button available.
            LocalFile.Write(path, next);
            settings = next;
            SetNextTick(now);
            SourceChanged(this, EventArgs.Empty);
            return true;
        }

        private void SetNextTick(DateTimeOffset now)
        {
            long delay = TimeSpan.FromSeconds(30).Ticks;
            foreach (var row in settings.Receipts)
                if (row != null && row.SnoozeUntilUtc > now.UtcDateTime.Ticks)
                    delay = Math.Min(delay, row.SnoozeUntilUtc - now.UtcDateTime.Ticks);
            timer.Interval = TimeSpan.FromTicks(Math.Max(TimeSpan.FromMilliseconds(100).Ticks, delay));
        }

        internal void SourceChanged(object sender, EventArgs args)
        {
            var changed = Changed;
            if (changed != null) changed(this, args);
        }

        internal void OpenInbox()
        {
            if (inbox == null)
            {
                inbox = new ReminderInboxWindow(this);
                inbox.Closed += delegate { inbox = null; };
                inbox.Show();
            }
            if (inbox.WindowState == System.Windows.WindowState.Minimized) inbox.WindowState = System.Windows.WindowState.Normal;
            inbox.Activate();
        }
    }
}
