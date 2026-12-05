using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml;
using Forms = System.Windows.Forms;
using CtrlDesk;

internal static class AppointmentZoneChecks
{
    private static readonly DateTime SeoulDay = new DateTime(2026,12,8), LocalDay = SeoulDay.AddDays(-1);
    private static readonly TimeZoneInfo Kr = TimeZoneInfo.FindSystemTimeZoneById(AppointmentTime.Seoul);
    private static readonly TimeZoneInfo Vn = TimeZoneInfo.FindSystemTimeZoneById(AppointmentTime.BacNinh);
    private static readonly DateTime Instant = new DateTime(2026,12,7,15,30,0,DateTimeKind.Utc);
    private static void Check(bool ok,string label)
    { if (!ok) throw new Exception(label); Console.WriteLine("PASS " + label); }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        { return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); }
    }

    private static CalendarEntry Find(PlannerStore store,DateTime day,string title)
    { return store.EventsBetween(day,day).Single(e=>e.Title==title); }

    private static void Press(UIElement control,Key key)
    {
        var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(control),Environment.TickCount,key);
        args.RoutedEvent=Keyboard.PreviewKeyDownEvent;
        control.RaiseEvent(args);
        if (!args.Handled) { args.RoutedEvent=Keyboard.KeyDownEvent;control.RaiseEvent(args); }
        WindowProbe.Idle();
    }

    private static void Data(string root)
    {
        var zone=Vn;
        var file=Path.Combine(root,"travel.json");
        var db=new PlannerStore(file,()=>zone);
        db.AddQuickAppointment(SeoulDay,"[서울] 00:30~01:10 고객 회의");
        var vn=Find(db,LocalDay,"고객 회의");
        var saved=db.Appointment(vn.Id);
        Check(vn.Start==LocalDay.AddHours(22.5) && vn.End==LocalDay.AddHours(23).AddMinutes(10) && vn.StartUtc==Instant &&
            vn.OccurrenceDay==SeoulDay && !db.EventsBetween(SeoulDay,SeoulDay).Any(),"Dec 8 Seoul 00:30–01:10 appears only on Dec 7 in Bac Ninh");
        Check(saved.Day=="2026-12-08" && saved.StartsAt=="00:30" && saved.TimeZoneId==AppointmentTime.Seoul &&
            Reminders.Key(vn)==Reminders.Key(Find(new PlannerStore(file,()=>Kr),SeoulDay,"고객 회의")),"original wall time, named zone and reminder identity survive travel and restart");
        var bytes=File.ReadAllBytes(file);
        var before=db.Events.Single();
        zone=Kr;
        db.RefreshDisplayZone();
        var after=db.Events.Single();
        Check(before.Id==after.Id && after.Start==SeoulDay.AddMinutes(30) && after.StartUtc==Instant && File.ReadAllBytes(file).SequenceEqual(bytes),"switching the display clock invalidates cached views without rewriting the planner");
        db.AddQuickAppointment(SeoulDay,"[가족] 가족 기념일");
        db.AddQuickAppointment(SeoulDay,"09:00 기존 방식 회의");
        zone=Vn;
        db.RefreshDisplayZone();
        Check(Find(db,SeoulDay,"가족 기념일").AllDay && Find(db,SeoulDay,"기존 방식 회의").Start.Hour==9 &&
            Find(db,SeoulDay,"기존 방식 회의").StartUtc==null,"all-day and untagged appointments retain the original local date and time");
        db.AddQuickAppointment(SeoulDay,"[가족] [박닌] 23:30 가족 약속");
        zone=Kr;
        db.RefreshDisplayZone();
        var family=Find(db,SeoulDay.AddDays(1),"가족 약속");
        var privateCopy=CalendarVisibility.ForView(family,CalendarAudience.Work);
        Check(family.Start.Hour==1 && privateCopy.IsBusyPlaceholder && privateCopy.StartUtc==family.StartUtc &&
            privateCopy.TimeZoneId==null && !privateCopy.Title.Contains("약속"),"personal cross-midnight time remains occupied without disclosing the title or origin");
        var missing=false;
        try{db.AddQuickAppointment(SeoulDay,"[서울] 고객 회의");}catch(PlannerInputException){missing=true;}
        Check(missing && db.Events.Count(e=>e.Title=="고객 회의")==1,"a tagged line missing its time does not create an all-day meeting");
        var copy=new PlannerStore(Path.Combine(root,"copied.json"),()=>Vn);
        copy.MergeTransfer(db.TransferSnapshot(),delegate{});
        Check(Find(copy,LocalDay,"고객 회의").StartUtc==Instant && copy.MergeTransfer(db.TransferSnapshot(),delegate{})==0,"portable import preserves the instant and remains idempotent");
        var invalid=db.TransferSnapshot();
        invalid.Appointments.First(x=>x.Id==vn.Id).TimeZoneId="Missing/Zone";
        bool rejected=false;
        try{copy.MergeTransfer(invalid,delegate{});}catch(PlannerInputException){rejected=true;}
        Check(rejected && Find(copy,LocalDay,"고객 회의").StartUtc==Instant,"unknown zone is rejected before merge changes the destination");
        var future=invalid.Appointments.First(x=>x.Id==vn.Id);
        future.Id="future";
        future.Day="2040-06-01";
        future.Repeat=RecurringPlan.Weekly;
        var safeFile=Path.Combine(root,"copied.json");
        var safeBytes=File.ReadAllBytes(safeFile);
        rejected=false;
        try{copy.MergeTransfer(invalid,delegate{});}catch(PlannerInputException){rejected=true;}
        Check(rejected && File.ReadAllBytes(safeFile).SequenceEqual(safeBytes),"a malformed future recurring zone is rejected before the existing file is written");
        var oldPath=Path.Combine(root,"old.json");
        File.WriteAllText(oldPath,"{\"Appointments\":[{\"Id\":\"legacy\",\"Title\":\"기존 회의\",\"Day\":\"2026-12-08\",\"StartsAt\":\"00:30\"}],\"Tasks\":[]}");
        Check(Find(new PlannerStore(oldPath,()=>Kr),SeoulDay,"기존 회의").Start==Find(new PlannerStore(oldPath,()=>Vn),SeoulDay,"기존 회의").Start,"old JSON with no zone still follows its entered wall clock");
        var year=QuickPlan.ZonedDraft("[박닌] 23:30 연말 인계",new DateTime(2026,12,31),true);
        Check(AppointmentTime.Dual(year.Start,year.End,year.TimeZoneId).Contains("2027/1/1") && AppointmentTime.Dual(year.Start,year.End,year.TimeZoneId).Contains("2026/12/31"),"cross-year entry previews both calendar years");
        var opaque=new PlannerAppointment{Id="allday",Day="2026-12-08",Title="종일",TimeZoneId=AppointmentTime.Seoul};
        db.Save(opaque);
        Check(db.Appointment("allday").TimeZoneId==null && Find(db,SeoulDay,"종일").StartUtc==null,"removing the time also clears the zone and keeps the written date");
    }

    private static void Recurrence(string root)
    {
        var ny=TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var db=new PlannerStore(Path.Combine(root,"weekly.json"),()=>ny);
        var before=new DateTime(2027,3,9);
        var after=before.AddDays(7);
        db.AddQuickAppointment(before,"매주 화 [서울] 09:00 도면 회의");
        var winter=Find(db,before.AddDays(-1),"도면 회의");
        var summer=Find(db,after.AddDays(-1),"도면 회의");
        Check(winter.Start.Hour==19 && summer.Start.Hour==20 && winter.OccurrenceDay==before && summer.OccurrenceDay==after &&
            winter.StartUtc==before && summer.StartUtc==after,"weekly Seoul 09:00 stays fixed when the desktop enters US daylight saving time");
        Check(summer.Id.EndsWith("@20270316") && db.EventsBetween(after,after).Length==0,"weekday rule and occurrence identity use the origin date while the desktop shows Monday");
        var fall=new DateTime(2027,11,7);
        var late=new PlannerAppointment {Day="2027-11-07",TimeZoneId=AppointmentTime.Seoul,Title="가상 야간 회의",StartsAt="15:30"}.ToEntry();
        var fold=AppointmentTime.Project(late,ny);
        Check(fold.Start==fall.AddHours(1.5) && fold.StartUtc==fall.AddHours(6.5) &&
            Reminders.Message(new[]{fold},fold.Start.AddMinutes(-10),fold.StartUtc.Value.AddMinutes(-70)).Contains("70분 후"),"repeated local hour preserves the absolute start and elapsed minutes");
        var proposed=AppointmentTime.MoveTo(winter,summer.Start.Date,ny);
        Check(proposed.Start==summer.Start && proposed.OccurrenceDay==after,"drag across DST previews the actual local hour of the originating meeting");
    }

    private static void Alarms(string root,Application app)
    {
        var zone=Vn;
        var db=new PlannerStore(Path.Combine(root,"alarm-planner.json"),()=>zone);
        db.AddQuickAppointment(SeoulDay,"[서울] 00:30 고객 알림 회의");
        var now=new DateTimeOffset(Instant.AddMinutes(-11)).ToOffset(TimeSpan.FromHours(7));
        var notices=new List<string>();
        var file=Path.Combine(root,"receipts.json");
        string key;
        using(var cloud=new CloudLibrary(app.Dispatcher,root))
        using(var tray=new Forms.NotifyIcon())
        {
            Func<ReminderClock> make=()=>new ReminderClock(file,db,cloud,tray,()=>CalendarAudience.All,()=>now,(title,body)=>notices.Add(body));
            using(var clock=make())
            {
                Check(!clock.Announce(now),"fixed meeting does not announce at eleven minutes before");
                now=now.AddMinutes(1);
                Check(clock.Announce(now) && notices.Single().Contains("22:30") && notices.Single().Contains("10분 후"),"one notification at 22:20 ICT for the 22:30 meeting");
                key=clock.Inbox(now).Single().Key;
                Check(clock.ChangeReminder(key,true,now),"snooze is stored against the absolute occurrence key");
            }
            zone=Kr;
            now=now.ToOffset(TimeSpan.FromHours(9));
            db.RefreshDisplayZone();
            using(var clock=make())
            {
                Check(!clock.Announce(now) && clock.Inbox(now).Single().Key==key && clock.Inbox(now).Single().Entry.Start==SeoulDay.AddMinutes(30),"restarted Seoul desktop sees the same snoozed occurrence on Dec 8");
                now=now.AddMinutes(10);
                Check(clock.Announce(now) && notices.Count==2 && notices.Last().Contains("00:30") && !clock.Announce(now),"the snooze returns exactly once at the original instant");
            }
        }
    }

    private static void Screens(string root,Application app)
    {
        var file=Path.Combine(root,"screen-planner.json");
        var zone=Vn;
        var db=new PlannerStore(file,()=>zone);
        var prefs=new DesktopPreferences(Path.Combine(root,"layout.json"));
        var size=prefs.Size.Copy();
        size.WeekView=false;
        size.DetailView=null;
        prefs.Apply(size);
        var editor=new PlannerEditor(db,prefs);
        var archive=new FolderArchive(Path.Combine(root,"자료"));
        using(var cloud=new CloudLibrary(app.Dispatcher,root))
        using(var fx=new ExchangeRateFeed(Path.Combine(root,"exchange.json"),new Offline()))
        using(var board=new DashboardView(cloud,db,prefs,editor,archive,fx,delegate{},delegate{},delegate{}))
        {
            var win=new Window{Content=board,Width=1220,Height=760,Background=Ui.Surface};
            WindowProbe.Isolate(win);
            win.Show();
            WindowProbe.Idle();
            try
            {
                var grid=WindowProbe.All<CalendarView>(board).Single();
                grid.SetDate(SeoulDay,true);
                WindowProbe.Idle();
                grid.WriteOn(SeoulDay);
                WindowProbe.Idle();
                var box=WindowProbe.Named<TextBox>(grid,"2026-12-08 일정 입력");
                box.Text="[서울] 00:30 고객 회의";
                WindowProbe.Idle();
                var footer=(TextBlock)typeof(CalendarView).GetField("selection",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(grid);
                Check(footer.Text.Contains("서울 12/8 (화) 00:30") && footer.Text.Contains("박닌 12/7 (월) 22:30") && !db.Events.Any(),"dual dates appear as the line is typed and before anything is saved");
                WindowProbe.Snap(win,root,"zone-inline");
                Press(box,Key.Escape);
                Check(!db.Events.Any() && !footer.Text.Contains("박닌"),"Escape removes the unsaved preview and leaves the calendar empty");
                grid.WriteOn(SeoulDay);
                WindowProbe.Idle();
                box=WindowProbe.Named<TextBox>(grid,"2026-12-08 일정 입력");
                box.Text="[서울] 00:30 고객 회의";
                Press(box,Key.Enter);
                var entry=Find(db,LocalDay,"고객 회의");
                Check(grid.SelectedDay==LocalDay && grid.EntriesOn(LocalDay).Any(e=>e.Id==entry.Id) && grid.EntriesOn(SeoulDay).Length==0,"Enter goes directly to the Bac Ninh date containing the stored meeting");
                var tile=WindowProbe.All<Button>(grid).First(b=>(AutomationProperties.GetName(b)??"").Contains("고객 회의"));
                Check(AutomationProperties.GetName(tile).Contains("서울 12/8") && tile.ToolTip.ToString().Contains("박닌 12/7"),"calendar chip tooltip and accessible name explain both local dates");
                var link=db.SaveMinutes(entry,db.Meeting(entry),"도면 검토","R03","회신");
                Check(link.Day=="2026-12-08","minutes bind to the meeting's original date from the previous day's desktop cell");
                var xlsx=Path.Combine(root,MeetingMinutesWorkbook.FileName(entry));
                MeetingMinutesWorkbook.Write(xlsx,entry,link);
                using(var pkg=Package.Open(xlsx,FileMode.Open,FileAccess.Read))
                {
                    var xml=new XmlDocument();
                    using(var s=pkg.GetPart(new Uri("/xl/worksheets/sheet1.xml",UriKind.Relative)).GetStream())xml.Load(s);
                    var cells=xml.GetElementsByTagName("c","http://schemas.openxmlformats.org/spreadsheetml/2006/main").OfType<XmlElement>().ToDictionary(c=>c.GetAttribute("r"));
                    Check(Path.GetFileName(xlsx).StartsWith("2026-12-08") && cells["C5"].InnerText==SeoulDay.ToOADate().ToString(CultureInfo.InvariantCulture) &&
                        cells["C6"].InnerText.Contains("서울 12/8") && cells["C6"].InnerText.Contains("박닌 12/7"),"Excel minutes have a stable filename, a real origin date and both clock readings");
                }
                editor.Appointment(LocalDay,entry.Id);
                WindowProbe.Idle();
                var form=app.Windows.OfType<Window>().Single(x=>x.Title=="일정 수정");
                WindowProbe.Isolate(form);
                form.Width=480;
                form.Height=625;
                WindowProbe.Idle();
                var picker=WindowProbe.Named<ComboBox>(form,"입력 시간대");
                var day=WindowProbe.Named<DatePicker>(form,"날짜");
                var clock=WindowProbe.Named<TextBox>(form,"시작 시각");
                var hint=WindowProbe.Named<TextBlock>(form,"서울·박닌 시각");
                Check(day.SelectedDate==SeoulDay && clock.Text=="00:30" && picker.SelectedIndex==1 && hint.Text.Contains("박닌 12/7"),"meeting editor reopens the origin date, time and named zone");
                WindowProbe.Snap(form,root,"zone-editor");
                form.Width=345;
                form.Height=500;
                WindowProbe.Idle();
                picker.SelectedIndex=2;
                Check(hint.Text.Contains("서울 12/8 (화) 02:30") && hint.ActualWidth>80,"changing the origin in a narrow editor updates the second clock");
                var original=File.ReadAllBytes(file);
                using(var held=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None))
                { WindowProbe.Click(form,"저장");Check(form.IsVisible && picker.SelectedIndex==2 && clock.Text=="00:30","failed save leaves the zone selection and draft open"); }
                Check(File.ReadAllBytes(file).SequenceEqual(original),"failed edit preserves original appointment and minutes");
                WindowProbe.Click(form,"닫기");
                var bytes=File.ReadAllBytes(file);
                zone=Kr;
                board.UpdateToday();
                WindowProbe.Idle();
                Check(grid.EntriesOn(SeoulDay).Any(e=>e.Id==entry.Id) && !grid.EntriesOn(LocalDay).Any() && File.ReadAllBytes(file).SequenceEqual(bytes),"open desktop updates automatically after the PC display zone changes");
                zone=Vn;
                board.UpdateToday();
                WindowProbe.Idle();
                db.AddQuickAppointment(SeoulDay,"[서울] 매주 화 00:30 주간 자료 회의");
                var repeat=Find(db,LocalDay.AddDays(7),"주간 자료 회의");
                var originalId=repeat.Id;
                db.SaveMinutes(repeat,db.Meeting(repeat),"두 번째","도면","확인");
                editor.Appointment(repeat.Start.Date,repeat.Id);
                WindowProbe.Idle();
                var recurringForm=app.Windows.OfType<Window>().Single(x=>x.Title=="일정 수정");
                WindowProbe.Isolate(recurringForm);
                Check(WindowProbe.Named<DatePicker>(recurringForm,"날짜").SelectedDate==SeoulDay.AddDays(7),"editing a December 14 desktop occurrence opens the December 15 source date");
                WindowProbe.Click(recurringForm,"닫기");
                var to=repeat.Start.Date.AddDays(2);
                Check(grid.MoveEntry(repeat,to),"a zoned recurring occurrence can be dragged to the chosen displayed date");
                var detached=Find(db,to,"주간 자료 회의");
                Check(detached.Id!=originalId && detached.OccurrenceDay==to.AddDays(1) && db.Meeting(detached).Agenda=="두 번째" &&
                    !db.EventsBetween(repeat.Start.Date,repeat.Start.Date).Any(e=>e.Id==originalId) && Find(db,LocalDay,"주간 자료 회의").Id!=detached.Id,
                    "move detaches the intended source occurrence and carries its minutes without changing the earlier week");
                db.Undo();
                Check(Find(db,repeat.Start.Date,"주간 자료 회의").Id==originalId && db.Meeting(repeat).Agenda=="두 번째","undo restores the original zoned occurrence and its minutes");
            }
            finally{foreach(var window in app.Windows.OfType<Window>().ToArray())window.Close();}
        }
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var root=Directory.CreateDirectory(Path.Combine(args[0],"appointment-zone")).FullName;
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Data(root);
            Recurrence(root);
            Alarms(root,app);
            Screens(root,app);
            app.Shutdown();
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
