using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using CtrlDesk;

internal static class ReminderFlowChecks
{
    private static readonly DateTimeOffset Morning = new DateTimeOffset(2027, 1, 11, 9, 20, 0, TimeSpan.FromHours(7));
    private const string Meeting = "가상 고객 도면 회의";
    private const string Other = "가상 설계 검토";
    private const string Deadline = "가상 수정본 제출";
    private static void Check(bool passed, string name)
    { if (!passed) throw new Exception(name); Console.WriteLine("PASS " + name); }

    private sealed class Rig : IDisposable
    {
        internal readonly string Pathname;
        internal readonly PlannerStore Planner;
        internal readonly DesktopPreferences View;
        internal readonly CloudLibrary Cloud;
        internal readonly Forms.NotifyIcon Tray;
        internal readonly ReminderClock Clock;
        internal readonly List<string> Notices = new List<string>();
        internal DateTimeOffset Now = Morning;

        internal Rig(string folder)
        {
            Directory.CreateDirectory(folder);
            Pathname = Path.Combine(folder, "reminders.json");
            Planner = new PlannerStore(Path.Combine(folder, "planner.json"));
            View = new DesktopPreferences(Path.Combine(folder, "layout.json"));
            Cloud = new CloudLibrary(Dispatcher.CurrentDispatcher, folder);
            Tray = new Forms.NotifyIcon();
            Clock = new ReminderClock(Pathname, Planner, Cloud, Tray, () => View.Size.Audience,
                () => Now, (title, text) => Notices.Add(title + "\n" + text));
            View.Changed += Clock.SourceChanged;
        }

        internal bool Poll(DateTimeOffset now) { Now = now; return Clock.Announce(Now); }
        internal ReceivedReminder[] Rows { get { return Clock.Inbox(Now); } }
        internal ReceivedReminder Find(string title) { return Rows.Single(r => r.Entry.Title == title); }
        internal void Audience(CalendarAudience audience)
        {
            var size = View.Size.Copy();
            size.Audience = audience;
            View.Apply(size);
        }

        internal void Seed()
        {
            Planner.Save(new PlannerAppointment { Id="customer-qa", Title=Meeting, Day="2027-01-04", Repeat=RecurringPlan.Weekly,
                StartsAt="09:30", EndsAt="10:30", Category=WorkCategory.Meeting });
            Planner.Save(new PlannerAppointment { Id="other-qa", Title=Other, Day="2027-01-11", StartsAt="09:32" });
            Planner.Save(new PlannerTask { Id="deliver-qa", Title=Deadline, DueDay="2027-01-11", DueTime="09:36" });
        }

        internal ReminderInboxWindow Open()
        {
            using (var menu = Clock.Menu())
                menu.DropDownItems.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "받은 알림 열기").PerformClick();
            WindowProbe.Idle();
            var win = Application.Current.Windows.OfType<ReminderInboxWindow>().Single();
            WindowProbe.Isolate(win);
            win.Width = 320;
            win.Height = 324;
            WindowProbe.Idle();
            return win;
        }

        public void Dispose()
        {
            View.Changed -= Clock.SourceChanged;
            Clock.Dispose();
            Tray.Dispose();
            Cloud.Dispose();
        }
    }

    private static void KeyAt(UIElement control, Key key)
    {
        var src = PresentationSource.FromVisual(control);
        var args = new KeyEventArgs(Keyboard.PrimaryDevice,src,Environment.TickCount,key) { RoutedEvent=Keyboard.PreviewKeyDownEvent };
        control.RaiseEvent(args);
        WindowProbe.Idle();
    }

    private static void Individual(string root)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root,"individual")).FullName;
        File.WriteAllText(Path.Combine(dir,"reminders.json"), "{\"Lead\":10,\"Briefing\":false,\"LastBriefing\":\"2027-01-10\"}");
        string token;
        using (var r = new Rig(dir))
        {
            r.Seed();
            Check(r.Clock.Settings.Lead==10 && !r.Clock.Settings.Briefing, "older reminder preferences keep the user's choices");
            Check(r.Poll(Morning) && r.Notices.Single().Contains(Meeting) && r.Rows.Length==1 &&
                r.Tray.BalloonTipTitle == ReminderClock.AgendaBalloon, "09:20 Windows notification targets the received reminders view");
            int calendarClicks=0, updateClicks=0;
            Program.BindNotificationClick(r.Tray,r.Clock.OpenInbox,delegate { updateClicks++; },delegate { calendarClicks++; });
            var callback=typeof(Forms.NotifyIcon).GetMethod("OnBalloonTipClicked",BindingFlags.Instance|BindingFlags.NonPublic);
            Action click = delegate { callback.Invoke(r.Tray,callback.GetParameters().Length == 0 ? null : new object[]{EventArgs.Empty}); WindowProbe.Idle(); };
            click();
            var win=Application.Current.Windows.OfType<ReminderInboxWindow>().Single();
            WindowProbe.Isolate(win);
            win.Width=320;
            win.Height=324;
            WindowProbe.Idle();
            Check(win.IsVisible && calendarClicks==0 && updateClicks==0, "actual WinForms balloon-click callback opens the reminder picker");
            r.Tray.BalloonTipTitle="CtrlDesk 새 버전";
            click();
            r.Tray.BalloonTipTitle="";
            click();
            Check(updateClicks==1 && calendarClicks==1, "update and briefing notifications keep their respective destinations");
            var list = WindowProbe.Named<ListBox>(win,"받은 알림 목록");
            var snooze = WindowProbe.All<Button>(win).Single(b=>Equals(b.Content,"10분 미루기"));
            Check(WindowProbe.InClientArea(win,snooze) && list.Items.Count==1, "320-pixel inbox exposes exactly one selected reminder and its action");
            token = r.Find(Meeting).Key;
            using (var locked = new FileStream(r.Pathname, FileMode.Open, FileAccess.Read, FileShare.None))
                WindowProbe.Click(win,"10분 미루기");
            Check(snooze.IsEnabled && r.Find(Meeting).SnoozeUntilUtc==0 && WindowProbe.All<TextBlock>(win).Any(x=>x.Text.Contains("다시 시도")),
                "locked storage leaves the same reminder selected for retry");
            list.Focus();
            KeyAt(list,Key.Enter);
            Check(r.Find(Meeting).SnoozeUntilUtc == Morning.AddMinutes(10).UtcDateTime.Ticks && !snooze.IsEnabled,
                "Enter snoozes only the selected occurrence until 09:30");
            Check(!r.Clock.ChangeReminder(token,true,Morning.AddSeconds(30)), "a second click cannot extend an already snoozed reminder");
            KeyAt(win,Key.Escape);
            Check(!win.IsVisible && r.Rows.Length==1, "Escape closes the window without dismissing or extending the reminder");
            var raw = File.ReadAllText(r.Pathname);
            Check(!raw.Contains(Meeting) && !raw.Contains("customer-qa") && raw.Contains(token), "on-disk acknowledgements contain no title or source identifier");
        }
        using (var r = new Rig(dir))
        {
            Check(!r.Poll(Morning.AddMinutes(1)) && r.Find(Meeting).SnoozeUntilUtc>0 && r.Notices.Count==0,
                "09:21 restart preserves the snooze without an early duplicate");
            Check(r.Poll(Morning.AddMinutes(2)) && r.Notices.Last().Contains(Other) && !r.Notices.Last().Contains(Meeting),
                "another meeting fires on time at 09:22");
            Check(r.Poll(Morning.AddMinutes(6)) && r.Notices.Last().Contains(Deadline) && !r.Notices.Last().Contains(Meeting),
                "a separate task deadline fires on time at 09:26");
            var win=r.Open();
            Check(WindowProbe.All<TextBlock>(win).Any(x=>x.Text.Contains("09:30 다시 알림")) && r.Rows.Length==3,
                "the requested return time is visible alongside other active reminders");
            WindowProbe.Snap(win,root,"받은 알림");
            Check(!r.Poll(Morning.AddMinutes(10).AddSeconds(-1)), "a snoozed reminder does not fire a second early");
            Check(r.Poll(Morning.AddMinutes(10)) && r.Notices.Last().Contains(Meeting) &&
                !r.Notices.Last().Contains(Deadline) && r.Find(Meeting).SnoozeUntilUtc==0, "09:30 redelivery contains only the selected occurrence");
            var list=WindowProbe.Named<ListBox>(win,"받은 알림 목록");
            list.SelectedItem=list.Items.Cast<ListBoxItem>().Single(i=>((ReceivedReminder)i.Tag).Key==token);
            WindowProbe.Click(win,"알림 해제");
            Check(r.Rows.Length==2 && r.Planner.EventsBetween(Morning.Date,Morning.Date).Any(e=>e.Title==Meeting),
                "dismissing a reminder leaves the appointment and the other two rows intact");
        }
        using (var r = new Rig(dir))
        {
            Check(!r.Poll(Morning.AddMinutes(11)) && !r.Rows.Any(x=>x.Key==token), "another restart does not re-announce or reopen the dismissed row");
            Check(r.Poll(Morning.AddDays(7)) && r.Notices.Single().Contains(Meeting) && r.Find(Meeting).Key!=token,
                "next week's occurrence has an independent reminder");
        }
    }

    private static void Changes(string root)
    {
        var folder=Path.Combine(root,"changes");
        using (var r=new Rig(folder))
        {
            r.Seed();
            r.Poll(Morning);
            var row=r.Find(Meeting);
            r.Clock.ChangeReminder(row.Key,true,r.Now);
            var original=r.Planner.Appointment(row.Entry.Id).Copy();
            original.Day=PlannerStore.DayKey(Morning.Date);
            original.StartsAt="10:10";
            original.EndsAt="10:40";
            r.Planner.EditOccurrence(row.Entry.Id,Morning.Date,original,RepeatScope.One);
            r.Poll(Morning.AddMinutes(2));
            var other=r.Find(Other);
            r.Clock.ChangeReminder(other.Key,true,r.Now);
            r.Planner.DeleteAppointment(other.Entry.Id);
            r.Poll(Morning.AddMinutes(6));
            var deadline=r.Find(Deadline+" 마감");
            r.Clock.ChangeReminder(deadline.Key,true,r.Now);
            r.Planner.SetDone("deliver-qa",true);
            Check(r.Rows.Length==0 && !r.Clock.ChangeReminder(row.Key,true,r.Now), "moved, canceled and completed items disappear and a stale action cannot revive them");
            var win=r.Open();
            Check(WindowProbe.All<TextBlock>(win).Any(t=>t.IsVisible && t.Text.Contains("받은 알림이 없습니다")), "the empty inbox explains that there are no recent reminders");
            Check(!r.Poll(Morning.AddMinutes(10)) && !r.Poll(Morning.AddMinutes(12)) && !r.Poll(Morning.AddMinutes(17)),
                "the old three snooze deadlines stay silent");
            Check(r.Poll(Morning.AddMinutes(40)) && r.Notices.Last().Contains("10:10 "+Meeting),
                "the moved meeting fires at its new lead time with the original series still intact");
        }
    }

    private static void Waking(string root)
    {
        var dir=Path.Combine(root,"asleep");
        using (var r=new Rig(dir))
        {
            r.Seed();
            r.Planner.Save(new PlannerAppointment {Id="old", Title="오래된 가상 약속",Day="2027-01-08", StartsAt="08:00"});
            r.Poll(Morning.AddHours(-2));
        }
        using (var r=new Rig(dir))
        {
            var wake=Morning.AddHours(1);
            using (var locked=new FileStream(r.Pathname,FileMode.Open,FileAccess.Read,FileShare.None))
                Check(!r.Poll(wake) && r.Notices.Count==0, "a failed durable notification save is retried without announcing a duplicate");
            Check(r.Poll(wake) && r.Notices.Count==1 && r.Notices[0].Contains("놓친 알림 3건") && r.Rows.Length==3 &&
                !r.Notices[0].Contains("오래된") && !r.Notices[0].Contains(" · 지금"),
                "one wake-up notification groups missed meetings and a task, omitting stale events");
            Check(!r.Poll(wake.AddSeconds(30)), "the next timer tick is quiet after catch-up");
            var key=r.Find(Meeting).Key;
            r.Clock.ChangeReminder(key,true,wake);
            Check(r.Poll(wake.AddMinutes(11)) && r.Notices.Count==2 && r.Notices.Last().Contains(Meeting) &&
                !r.Notices.Last().Contains(Deadline), "an overdue snooze after sleep returns once");
        }
        using (var r=new Rig(dir)) Check(!r.Poll(Morning.AddHours(1).AddMinutes(12)), "wake-up acknowledgements survive a second restart");
        var damaged=Directory.CreateDirectory(Path.Combine(root,"damaged")).FullName;
        var state=Path.Combine(damaged,"reminders.json");
        File.WriteAllText(state,"{broken");
        using (var r=new Rig(damaged))
        {
            r.Seed();
            Check(!r.Poll(Morning) && File.ReadAllText(state)=="{broken", "an unreadable legacy file is not replaced with empty acknowledgements");
            var win=r.Open();
            Check(WindowProbe.All<TextBlock>(win).Any(x=>x.IsVisible&&x.Text.Contains("읽을 수 없습니다")), "a storage load error is distinguished from an empty inbox");
            File.WriteAllText(state,"{\"Lead\":5,\"Briefing\":false}");
            Check(!r.Poll(Morning) && r.Clock.Settings.Lead==5 && r.Poll(Morning.AddMinutes(5)), "unlocking or repairing existing settings restores the selected five-minute lead");
        }
    }

    private static void PrivacyAndClock(string root)
    {
        using (var r=new Rig(Path.Combine(root,"private")))
        {
            var secret = new CalendarEntry { Id="private-id-qa", Title="가상 비공개 상담 Q7", Location="가상 상담실 B", Start=Morning.DateTime.AddMinutes(10),
                End=Morning.DateTime.AddMinutes(45), SourcePrivate=true, SubscriptionKey="sample-calendar", SubscriptionView=SubscriptionView.Life };
            typeof(CloudLibrary).GetProperty("Events",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(r.Cloud,new[] {secret},null);
            r.Audience(CalendarAudience.Work);
            Check(r.Poll(Morning) && r.Notices.Single().Contains("바쁨") && !r.Notices.Single().Contains("상담"),
                "work notifications show only a busy time for private subscriptions");
            var win=r.Open();
            var key=r.Rows.Single().Key;
            r.Audience(CalendarAudience.Life);
            WindowProbe.Idle();
            Check(WindowProbe.All<TextBlock>(win).Any(x=>x.Text==secret.Title), "the life view may show its own appointment");
            r.Clock.ChangeReminder(key,true,r.Now);
            r.Audience(CalendarAudience.Work);
            WindowProbe.Idle();
            Check(!WindowProbe.All<TextBlock>(win).Any(x=>x.Text.Contains("상담")) && !File.ReadAllText(r.Pathname).Contains("private-id-qa"),
                "changing back to work removes private text from the open window and shared balloon state");
            var abroad=Morning.AddMinutes(10).ToOffset(TimeSpan.FromHours(9));
            Check(r.Poll(abroad) && r.Notices.Last().Contains("바쁨") && !r.Notices.Last().Contains("상담"),
                "ten elapsed minutes survive a changed local offset and privacy is applied again");
            using(var settings=r.Clock.Menu())
            {
                var choices=settings.DropDownItems.OfType<Forms.ToolStripMenuItem>();
                choices.Single(i=>Equals(i.Tag,0)).PerformClick();
                Check(r.Rows.Length==0 && !r.Poll(abroad.AddMinutes(10)), "turning reminders off silences pending items");
                choices.Single(i=>Equals(i.Tag,10)).PerformClick();
                Check(!r.Poll(abroad.AddMinutes(10)), "re-enabling the lead does not replay a dismissed item");
            }
        }
    }

    private static void LateCloudAndMidnight(string root)
    {
        var path = Path.Combine(root,"late-cloud");
        using (var before=new Rig(path)) before.Poll(Morning.AddHours(-1));
        using (var r=new Rig(path))
        {
            r.Cloud.Google.Credentials=new CloudCredentials { ClientId="fixture", Session=new CloudSession { AccessToken="fixture" } };
            var wake=Morning.AddHours(1);
            Check(!r.Poll(wake), "local wake-up check can finish before a connected calendar loads");
            var remote=new CalendarEntry { Id="g-test\nmeeting", Title="가상 온라인 미팅", Start=Morning.DateTime.AddMinutes(10),
                End=Morning.DateTime.AddMinutes(40), SubscriptionKey="google-fixture", SubscriptionView=SubscriptionView.Work };
            typeof(CloudLibrary).GetProperty("Events",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(r.Cloud,new[]{remote},null);
            r.Cloud.Google.SyncedAt=wake.AddMinutes(3).DateTime;
            Check(r.Poll(wake.AddMinutes(3)) && r.Notices.Count==1 && r.Notices[0].Contains(remote.Title) &&
                !r.Poll(wake.AddMinutes(4)), "late Google refresh catches the missed event exactly once without sending a network request");
        }
        using (var r=new Rig(Path.Combine(root,"midnight")))
        {
            var before = new DateTimeOffset(2027,1,11,23,56,0,TimeSpan.FromHours(7));
            r.Planner.Save(new PlannerAppointment {Id="night",Title="가상 야간 회의",Day="2027-01-12",StartsAt="00:05"});
            r.Poll(before);
            r.Clock.ChangeReminder(r.Rows.Single().Key,true,before);
            Check(!r.Poll(before.AddMinutes(9)) && r.Poll(before.AddMinutes(10)) && r.Notices.Last().StartsWith("다시 알림"),
                "a 23:56 snooze returns once at 00:06 on the next day");
        }
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var root=Directory.CreateDirectory(Path.Combine(args[0],"reminder-flow")).FullName;
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            Individual(root);
            Changes(root);
            Waking(root);
            PrivacyAndClock(root);
            LateCloudAndMidnight(root);
            app.Shutdown();
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
