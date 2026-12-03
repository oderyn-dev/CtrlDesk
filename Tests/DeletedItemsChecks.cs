using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using WorkCalendar;

internal static class DeletedItemsChecks
{
    private const string Subject = "가상 고객 도면 검토 회의";
    private const string ActionTitle = "가상 수정본 확인";
    private static readonly DateTime Day = new DateTime(2027, 1, 11);
    private static readonly CalendarAudience All = CalendarAudience.All;

    private static void Check(bool pass, string name)
    {
        if (!pass) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    private static PlannerAppointment Series()
    {
        return new PlannerAppointment { Id = "series", Title = Subject, Day = "2027-01-04", Repeat = RecurringPlan.Weekly,
            RepeatUntil = "2027-03-01", StartsAt = "09:30", EndsAt = "10:20", Place = "가상 검토실", Category = WorkCategory.Meeting };
    }

    private static CalendarEntry Entry(PlannerStore db, DateTime day)
    {
        return db.EventsBetween(day, day).Single(e => e.Id == RecurringPlan.OccurrenceId("series", day));
    }

    private static DeletedPlannerItem Row(PlannerStore db, string title)
    {
        return db.RecentlyDeleted(All).Single(r => r.Title == title);
    }

    private static bool Blocked(Action action)
    {
        try { action(); return false; } catch (PlannerInputException) { return true; }
    }

    private static void KeyAt(UIElement control, Key key)
    {
        var source = PresentationSource.FromVisual(control);
        control.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent });
        control.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyUpEvent });
        WindowProbe.Idle();
    }

    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    // Answer only the confirmation owned by this offscreen synthetic editor.
    private static void DeleteInEditor(Window window, bool yes)
    {
        WindowProbe.Isolate(window);
        var owner = new WindowInteropHelper(window).Handle;
        var title = window.Title; var process = Process.GetCurrentProcess().Id;
        var answer = Task.Run(delegate {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 8000)
            {
                var popup = IntPtr.Zero;
                while ((popup = FindWindowEx(IntPtr.Zero, popup, "#32770", title)) != IntPtr.Zero)
                {
                    int pid;
                    GetWindowThreadProcessId(popup, out pid);
                    if (pid == process && GetWindow(popup, 4) == owner)
                        return PostMessage(popup, 0x111, (IntPtr)(yes ? 6 : 7), IntPtr.Zero);
                }
                Thread.Sleep(15);
            }
            Console.Error.WriteLine("Timed out waiting for the synthetic editor confirmation.");
            Environment.Exit(1);
            return false;
        });
        WindowProbe.Click(window, "삭제");
        Check(answer.Result, yes ? "confirmed deletion in the Windows editor" : "canceled deletion in the Windows editor");
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); }
    }

    private static void Workflow(string root, Application app)
    {
        var path = Path.Combine(root, "calendar.json");
        File.WriteAllText(path, "{\"Appointments\":[],\"Tasks\":[]}");
        var db = new PlannerStore(path);
        Check(db.Problem == null && db.RecentlyDeleted(All).Length == 0, "legacy calendar opens with an empty recovery list");
        db.Save(Series());
        db.SetColor("series", "purple");
        var before = Entry(db, Day);
        var note = db.SaveMinutes(before, db.Meeting(before), "가상 광센서 검토", "R03에 반영", ActionTitle);
        var evidenceFile = Path.Combine(root, "가상 결선 R03.txt");
        File.WriteAllText(evidenceFile, "Q4");
        note.Files = new[] { new MeetingEvidence { FileName = "가상 결선 R03.txt", ArchivedPath = evidenceFile, Revision = "R03" } };
        db.SaveMeeting(note);
        var task = db.AddMeetingAction(db.Meeting(before), ActionTitle, Day.AddDays(2));
        db.SetColor(task.Id, "purple");
        var second = new PlannerAppointment { Id = "independent", Day = "2027-01-12", Title = "도면 수정" };
        db.Save(second);
        var prefs = new DesktopPreferences(Path.Combine(root, "view.json"));
        var editor = new PlannerEditor(db, prefs);
        editor.Appointment(Day, before.Id);
        var form = app.Windows.OfType<Window>().Single(x => x.Title == "일정 수정");
        DeleteInEditor(form, false);
        Check(Entry(db, Day).Id == before.Id && db.RecentlyDeleted(All).Length == 0, "cancel leaves occurrence, minutes and history live");
        DeleteInEditor(form, true);
        editor.Task(task.Id);
        DeleteInEditor(app.Windows.OfType<Window>().Single(x => x.Title == "할 일 수정"), true);
        editor.Appointment(Day.AddDays(1), second.Id);
        form = app.Windows.OfType<Window>().Single(x => x.Title == "일정 수정"); WindowProbe.Isolate(form);
        WindowProbe.Named<TextBox>(form, "제목").Text = "도면 수정 · R04 완료"; WindowProbe.Click(form, "저장");
        Check(db.Meetings.Length == 0 && db.WorkMeetings.Length == 0 && db.Task(task.Id) == null, "deleted records leave active meetings and tasks together");
        Check(Blocked(() => db.SaveMinutes(before, note, "뒤늦은 창", "", "")) &&
            Blocked(() => db.AddMeetingAction(note, "뒤늦은 작업", null)), "stale editors cannot recreate deleted meeting details");
        db.EditOccurrence(before.Id, Day, null, RepeatScope.One); db.DeleteTask(task.Id);
        Check(db.RecentlyDeleted(All).Length == 2, "double deletion of an occurrence and task creates no duplicates");
        var backup = Path.Combine(root, "backup.json"); db.Backup(backup);
        Check(db.TransferSnapshot().DeletedItems == null && !File.ReadAllText(backup).Contains("가상 광센서 검토") &&
            db.TransferSnapshot().Meetings.Length == 0, "portable records and legacy JSON omit deleted minutes and recovery payloads");
        db = new PlannerStore(path);
        var meetingToken = Row(db, Subject).Token;
        Check(!db.CanUndo && db.RecentlyDeleted(All).Length == 2 && Entry(db, Day.AddDays(7)).Color == "purple", "restart keeps individual recoveries and the neighboring occurrence");
        var archive = new FolderArchive(Path.Combine(root, "archive"));
        using (var cloud = new CloudLibrary(app.Dispatcher, root))
        using (var fx = new ExchangeRateFeed(Path.Combine(root, "fx.json"), new Offline()))
        using (var board = new DashboardView(cloud, db, prefs, new PlannerEditor(db,prefs), archive, fx, delegate {}, delegate {}, delegate {}))
        {
            var main = new Window { Content = board, Width = 1010, Height = 650, Background = Ui.Surface };
            WindowProbe.Isolate(main); main.Show(); WindowProbe.Idle();
            var arrow = WindowProbe.Named<Button>(main, "되돌리기");
            Check(arrow.IsEnabled, "the existing calendar undo button is available after restart");
            WindowProbe.Click(main, "되돌리기");
            var list = app.Windows.OfType<DeletedItemsWindow>().Single(); WindowProbe.Isolate(list);
            list.Width = 320; list.Height = 320; WindowProbe.Idle();
            var restore = WindowProbe.Named<Button>(list, Subject + " 복구");
            Check(WindowProbe.InClientArea(list, restore) && WindowProbe.InClientArea(list, WindowProbe.Named<Button>(list, ActionTitle+" 복구")),
                "both recoveries remain visible at 320 pixels");
            WindowProbe.Snap(list, root, "삭제 항목 복구");
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                WindowProbe.Click(list, Subject + " 복구");
            Check(db.RecentlyDeleted(All).Length == 2 && WindowProbe.All<TextBlock>(list).Any(t => t.Text.Contains("다시 복구")),
                "a write failure leaves the row and a visible retry message");
            restore = WindowProbe.Named<Button>(list, Subject + " 복구"); restore.Focus(); KeyAt(restore, Key.Enter);
            Check(db.RecentlyDeleted(All).Length == 1, "Enter restores the focused meeting after retry");
            WindowProbe.Click(list, ActionTitle + " 복구");
            Check(WindowProbe.All<TextBlock>(list).Any(t => t.Text.Contains("삭제한 항목이 없습니다")), "restoring the last row shows an empty state");
            KeyAt(list, Key.Escape);
            Check(!list.IsVisible, "Escape closes the recovery window");
            db.DeleteTask(task.Id);
            WindowProbe.Click(main, "되돌리기");
            var choices = arrow.ContextMenu;
            Check(choices.IsOpen && choices.Items.OfType<MenuItem>().All(x => x.IsEnabled),
                "the existing arrow offers both immediate undo and individual recovery after a later change");
            choices.Items.OfType<MenuItem>().Single(x => Equals(x.Header, "최근 삭제한 항목"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            choices.IsOpen = false; WindowProbe.Idle();
            var again = app.Windows.OfType<DeletedItemsWindow>().Single(); WindowProbe.Isolate(again);
            WindowProbe.Click(again, ActionTitle + " 복구"); again.Close();
            main.Close();
        }
        db = new PlannerStore(path);
        var entry = Entry(db, Day);
        var recovered = db.Meeting(entry);
        Check(entry.Id == before.Id && entry.Start == Day.AddHours(9.5) && entry.End == Day.AddHours(10).AddMinutes(20) &&
            entry.Location == before.Location && recovered.Agenda == note.Agenda && recovered.Decisions == note.Decisions && recovered.NextActions == ActionTitle,
            "original date, time, location and all minutes fields survive another restart");
        Check(recovered.ActionIds.Single() == task.Id && db.Task(task.Id).DueDay == "2027-01-13" && db.Tasks.Single(t => t.Id==task.Id).Color == "purple" &&
            File.ReadAllText(recovered.Files.Single().ArchivedPath) == "Q4", "the same action and dated evidence are relinked without copying");
        Check(db.Appointment(second.Id).Title == "도면 수정 · R04 완료" && !db.RestoreDeleted(meetingToken, All) &&
            db.EventsBetween(Day,Day).Count(e => e.Id == entry.Id) == 1, "later edits survive and a second recovery cannot duplicate the meeting");
    }

    private static void Scopes(string root)
    {
        var path = Path.Combine(root,"scopes.json");
        var db = new PlannerStore(path); db.Save(Series());
        var firstDate = PlannerStore.ParseDay(db.Appointment("series").Day);
        db.EditOccurrence("series", firstDate, null, RepeatScope.One);
        Check(!db.EventsBetween(firstDate, firstDate).Any() && Entry(db, Day).Start.Date == Day,
            "deleting only the first weekly occurrence leaves the next one on the calendar");
        db.RestoreDeleted(db.RecentlyDeleted(All).Single().Token, All);
        Check(Entry(db, firstDate).Start.Date == firstDate && Entry(db, Day).Start.Date == Day,
            "recovering the first occurrence preserves the recurring series anchor");
        var later = Day.AddDays(7); var following = Day.AddDays(14);
        db.EditOccurrence("series", later, null, RepeatScope.One);
        db.EditOccurrence("series", following, null, RepeatScope.Following);
        db.EditOccurrence("series", Day, null, RepeatScope.One);
        Check(db.RecentlyDeleted(All).Length == 3 && !db.EventsBetween(following,following).Any(), "single and following deletions keep separate scopes");
        var range = db.RecentlyDeleted(All).Single(r => r.Scope == RepeatScope.Following);
        db.RestoreDeleted(range.Token, All);
        Check(!db.EventsBetween(Day,Day).Any() && !db.EventsBetween(later,later).Any() && Entry(db,following).Start.Date == following,
            "recovering a range preserves earlier and later independent exclusions");
        db.DeleteAppointment("series");
        var single = db.RecentlyDeleted(All).Single(r => r.Day == PlannerStore.DayKey(Day));
        Check(Blocked(() => db.RestoreDeleted(single.Token, All)), "restoring a missing series first is required without creating a one-off");
        db = new PlannerStore(path);
        db.RestoreDeleted(db.RecentlyDeleted(All).Single(r=>r.Scope==RepeatScope.All).Token, All);
        db.RestoreDeleted(single.Token, All);
        Check(Entry(db,Day).Start.Date == Day && !db.EventsBetween(later,later).Any(), "whole series recovery and then one occurrence keep other exclusions");
        var remaining = db.RecentlyDeleted(All).Single();
        var changed = db.Appointment("series").Copy(); changed.StartsAt = "12:15"; changed.EndsAt = "13:00"; db.Save(changed);
        Check(Blocked(() => db.RestoreDeleted(remaining.Token, All)) && db.Appointment("series").StartsAt == "12:15" &&
            db.RecentlyDeleted(All).Length == 1, "a changed series time is never silently replaced");
        var t = new PlannerTask { Id="collision", Title="처음 할 일", Done=true, PlannedDay="2027-01-20" };
        db.Save(t); db.DeleteTask(t.Id);
        var old = Row(db,t.Title);
        db.Save(new PlannerTask {Id=t.Id, Title="같은 ID의 새 작업"});
        Check(Blocked(() => db.RestoreDeleted(old.Token, All)) && db.Task(t.Id).Title == "같은 ID의 새 작업", "an existing task identity is preserved");
        var shortEvent = new PlannerAppointment { Id="one", Day="2027-01-20", Title="단일 일정" };
        db.Save(shortEvent); db.DeleteAppointment(shortEvent.Id); db.Undo(); db = new PlannerStore(path);
        Check(db.Appointment(shortEvent.Id)!=null && !db.RecentlyDeleted(All).Any(r=>r.Title==shortEvent.Title), "immediate Undo also rolls back the deletion record");
        db.DeleteAppointment(shortEvent.Id);
        var oneToken = Row(db,shortEvent.Title).Token; db.RestoreDeleted(oneToken,All); db.Undo();
        Check(db.Appointment(shortEvent.Id)==null && db.RestoreDeleted(oneToken, All), "undoing a recovery returns the same recoverable item");
    }

    private static void PrivacyAndAge(string root)
    {
        var path = Path.Combine(root,"privacy.json");
        var db = new PlannerStore(path);
        db.Save(new PlannerAppointment { Id="home", Title="가상 비공개 약속", Day="2027-01-11", SourcePrivate=true });
        db.Save(new PlannerTask { Id="family", Title="가상 가족 약속", Activity=DesignActivity.Family });
        db.Save(new PlannerTask { Id="office", Title="가상 회신 확인", Activity=DesignActivity.Drawing });
        db.DeleteTask("family"); db.DeleteTask("office"); db.DeleteAppointment("home");
        var prefs = new DesktopPreferences(Path.Combine(root,"scope-view.json"));
        var view = prefs.Size.Copy(); view.Audience=CalendarAudience.Work; prefs.Apply(view);
        var list = new DeletedItemsWindow(db,prefs); WindowProbe.Isolate(list); list.Show(); WindowProbe.Idle();
        var personal = Row(db, "가상 비공개 약속");
        Check(db.RecentlyDeleted(CalendarAudience.Work).Length==1 && !db.RestoreDeleted(personal.Token, CalendarAudience.Work) &&
            !WindowProbe.All<TextBlock>(list).Any(x=>x.Text.Contains("가상 비공개") || x.Text.Contains("가상 가족")),
            "a work view neither reveals nor restores private or family records from a stale token");
        view=prefs.Size.Copy(); view.Audience=CalendarAudience.Life; prefs.Apply(view); WindowProbe.Idle();
        Check(db.RecentlyDeleted(CalendarAudience.Life).Length==2 && !WindowProbe.All<TextBlock>(list).Any(x=>x.Text.Contains("가상 회신")),
            "the open list switches audience without leaving old titles on screen");
        list.Close();
        var raw=CloudJson.Read<PlannerDocument>(File.ReadAllText(path));
        raw.DeletedItems.Single(r=>r.Token==personal.Token).RemovedUtcTicks = DateTime.UtcNow.AddDays(-31).Ticks;
        LocalFile.Write(path,raw); db=new PlannerStore(path);
        Check(db.RecentlyDeleted(All).Length==2 && !db.RestoreDeleted(personal.Token,All), "expired items stay unavailable after restart");
        db.AddQuickTask("가상 작업"); raw=CloudJson.Read<PlannerDocument>(File.ReadAllText(path));
        Check(raw.DeletedItems.Length==2 && !File.ReadAllText(path).Contains("가상 비공개 약속"), "the next successful save discards expired payloads");
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var root = Directory.CreateDirectory(Path.Combine(args[0], "deleted-items")).FullName;
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            Workflow(root,app); Scopes(root); PrivacyAndAge(root); app.Shutdown();
            return 0;
        }
        catch(Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
