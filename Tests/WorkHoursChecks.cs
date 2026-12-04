using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CtrlDesk;
using Forms = System.Windows.Forms;

internal static class WorkHoursChecks
{
    private static readonly DateTime Mon = new DateTime(2027, 1, 11);
    private static readonly TimeZoneInfo Vietnam = TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
    private static readonly TimeSpan One = TimeSpan.FromHours(1);
    private static readonly CalendarEntry[] Empty = new CalendarEntry[0];
    private static void Check(bool success, string message)
    { if (!success) throw new InvalidOperationException(message); Console.WriteLine("PASS " + message); }

    private static WorkPattern LocalPattern()
    {
        return new WorkPattern { Start="07:30", End="16:30", LunchStart="11:00", LunchEnd="12:00" }.Copy();
    }

    private static void Ranges()
    {
        var sat=Mon.AddDays(5);
        var home=LocalPattern();
        var settings=new DesktopSize { HomeCity="1591449", HomeHours=home, TravelCity="1835848" };
        var start=TimeZoneInfo.ConvertTime(WeatherCity.Find("1835848").InstantAt(Mon.AddHours(14)),Vietnam).DateTime;
        var meeting=new CalendarEntry {Title="가상 본사 회의",Start=start,End=start.AddMinutes(45),IsLocal=true,Activity=DesignActivity.CustomerMeeting};
        var cases=new[]{ meeting };
        Check(start==Mon.AddHours(12) && FreeTime.Find(cases,Mon.AddHours(11),One,null,settings,Vietnam)==Mon.AddHours(13),
            "Korean 14:00 meeting and Bac Ninh lunch leave 13:00 for one hour");
        Check(FreeTime.Find(cases,Mon.AddHours(11),One,Mon.AddHours(14).AddMinutes(-1),settings,Vietnam)==null &&
            FreeTime.Find(cases,Mon.AddHours(11),One,Mon.AddHours(14),settings,Vietnam)==Mon.AddHours(13),
            "exact deadline fits and one minute too early does not");
        var brief=Reminders.Briefing(cases,new TodoEntry[0],Mon.AddHours(11),CalendarAudience.Life,settings,Vietnam);
        Check(brief.Contains("빈 1시간 13:00") && !brief.Contains(meeting.Title), "a hidden work meeting stays busy without revealing its title");
        var fromUtc=Mon.AddHours(4);
        var utcMeeting=new CalendarEntry {Start=Mon.AddHours(5),End=Mon.AddHours(5.75)};
        Check(FreeTime.Find(new[]{utcMeeting},fromUtc,One,null,settings,TimeZoneInfo.Utc)==Mon.AddHours(6),
            "same Bac Ninh opening is expressed as 06:00 on a UTC desktop");
        home.Dates[PlannerStore.DayKey(Mon)]=false;
        Check(!FreeTime.Find(Empty,Mon,One,Mon.AddDays(1),settings,Vietnam).HasValue &&
            !Reminders.Briefing(Empty,new TodoEntry[0],Mon,CalendarAudience.All,settings,Vietnam).Contains("빈 1시간"), "a day off has no suggested work block or briefing time");
        Check(FreeTime.Find(Empty,sat,One,sat.AddDays(1),settings,Vietnam)==null, "ordinary Saturday stays closed");
        var trip=new WorkPattern {Start="09:00",End="17:00",LunchStart="",LunchEnd=""}.Copy();
        trip.Dates[PlannerStore.DayKey(sat)]=true;
        settings.WeatherMode="trip";
        settings.TravelUntil=PlannerStore.DayKey(sat);
        settings.TravelHours=trip;
        Check(FreeTime.Find(Empty,sat,TimeSpan.FromHours(2),sat.AddDays(1),settings,Vietnam)==sat.AddHours(7),
            "working Saturday in Seoul opens at 07:00 on the Bac Ninh desktop");
        Check(FreeTime.Find(Empty,sat.AddHours(15),One,null,settings,Vietnam)==Mon.AddDays(7).AddHours(7.5),
            "after the last travel day the home schedule returns automatically");
        var utcSat=sat.AddDays(-1).AddHours(22);
        Check(FreeTime.Find(Empty,utcSat,One,sat.AddHours(2),settings,TimeZoneInfo.Utc)==sat,
            "a Saturday override is keyed by the workplace date at the UTC Friday boundary");
        var overnight=new CalendarEntry {Start=Mon.AddDays(-1).AddHours(23),End=Mon.AddHours(9.25)};
        Check(FreeTime.Find(new[]{overnight},Mon.AddHours(7),One,Mon.AddHours(12),new DesktopSize{HomeHours=LocalPattern()},Vietnam)==Mon.AddHours(9.5),
            "previous-day work blocks the following morning through its end");
        var broken=LocalPattern();
        broken.LunchEnd="18:00";
        TimeSpan a,b,c,d;
        Check(broken.Periods(out a,out b,out c,out d)!=null, "lunch outside working hours is invalid");
        var noLunch=LocalPattern();
        noLunch.LunchStart=noLunch.LunchEnd="";
        Check(FreeTime.Find(Empty,Mon.AddHours(11.5),One,Mon.AddDays(1),new DesktopSize{HomeHours=noLunch},Vietnam)==Mon.AddHours(11.5),
            "empty lunch supports uninterrupted working days");
        var sunday=new DateTime(2027,3,14);
        var ny=WeatherCity.Search("New York City").First(v=>v.Country=="US" && v.Zone=="America/New_York");
        var dst=new WorkPattern{Days=1,Start="13:00",End="16:00",LunchStart="",LunchEnd=""};
        Check(FreeTime.Find(Empty,sunday,One,sunday.AddDays(1),new DesktopSize{HomeCity=ny.Id,HomeHours=dst},TimeZoneInfo.Utc)==sunday.AddHours(17),
            "Sunday afternoon in New York uses the post-transition offset for that time");
    }

    private static void Settings(string root)
    {
        var path=Path.Combine(root,"old-layout.json");
        File.WriteAllText(path,"{\"Width\":910,\"HomeCity\":\"1591449\",\"TravelCity\":\"1835848\"}");
        var prefs=new DesktopPreferences(path);
        Check(prefs.Size.HomeHours==null && FreeTime.Find(Empty,Mon,One,null,prefs.Size,TimeZoneInfo.Utc)==Mon.AddHours(8.5),
            "legacy preferences keep the desktop default before work hours are configured");
        using(var win=new AppearanceWindow(prefs,delegate{}))
        {
            WindowProbe.Isolate(win);
            win.Open();
            WindowProbe.Click(win,"생활·출장");
            var hours=WindowProbe.Named<Expander>(win,"근무시간");
            Check(!hours.IsExpanded,"work hours are tucked inside existing location settings");
            hours.IsExpanded=true;
            WindowProbe.Idle();
            win.Width=480;
            win.Height=630;
            WindowProbe.Idle();
            var start=WindowProbe.Named<TextBox>(win,"근무 시작");
            var end=WindowProbe.Named<TextBox>(win,"근무 종료");
            var lunch=WindowProbe.Named<TextBox>(win,"점심 시작");
            var back=WindowProbe.Named<TextBox>(win,"점심 종료");
            start.Text="07:30";
            end.Text="16:30";
            lunch.Text="11:00";
            back.Text="12:00";
            Check(WindowProbe.InClientArea(win,start) && WindowProbe.InClientArea(win,back) && start.ActualWidth>72,"time fields stay visible in narrow Windows settings");
            var place=WindowProbe.Named<ComboBox>(win,"근무 지역");
            place.SelectedIndex=1;
            WindowProbe.Idle();
            start.Text="09:00";
            var overrides=WindowProbe.Named<Expander>(win,"날짜별 근무·휴무");
            overrides.IsExpanded=true;
            WindowProbe.Idle();
            var date=WindowProbe.Named<DatePicker>(win,"근무 예외 날짜");
            date.SelectedDate=Mon.AddDays(5);
            WindowProbe.Click(win,"이날만 근무");
            date.SelectedDate=Mon.AddDays(4);
            WindowProbe.Click(win,"이날은 휴무");
            WindowProbe.Click(win,"요일대로");
            place.SelectedIndex=0;
            WindowProbe.Idle();
            Check(lunch.Text=="11:00" && start.Text=="07:30","changing the place retains unsaved edits in both profiles");
            back.Text="06:00";
            WindowProbe.Click(win,"완료");
            Check(win.IsVisible && prefs.Size.HomeHours==null && back.Text=="06:00","invalid hours keep the draft open and the prior settings intact");
            back.Text="12:00";
            using(var held=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                WindowProbe.Click(win,"근무시간 저장");
                Check(prefs.Size.HomeHours==null && WindowProbe.All<TextBlock>(win).Any(t=>t.Text.Contains("다시 시도")),
                    "storage error keeps the live profile unchanged and the form ready to retry");
            }
            var form = WindowProbe.All<WorkHoursSettings>(win).Single();
            var save = form.InputBindings.OfType<KeyBinding>().Single(k => k.Key == Key.Enter && k.Modifiers == ModifierKeys.Control);
            ((RoutedCommand)save.Command).Execute(null, start);
            WindowProbe.Idle();
            var reloaded=new DesktopPreferences(path).Size;
            Check(reloaded.HomeHours.LunchStart=="11:00" && reloaded.TravelHours.Works(Mon.AddDays(5)) &&
                reloaded.TravelHours.Dates.Count==1 && reloaded.Width==910,"saved profiles, date changes and original layout survive restart");
            place.SelectedIndex=1;
            WindowProbe.Idle();
            win.Width=670;
            win.Height=700;
            WindowProbe.Idle();
            WindowProbe.Snap(win,root,"work-hours");
            WindowProbe.Click(win,"완료");
            Check(!win.IsVisible,"Done closes valid settings");
        }
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));}
    }

    private static void Desktop(string root, Application app)
    {
        var day=Mon;
        var now=day.AddHours(11);
        var prefs=new DesktopPreferences(Path.Combine(root,"desktop.json"));
        var hours=LocalPattern();
        hours.Dates[PlannerStore.DayKey(Mon.AddDays(5))]=true;
        prefs.SaveWorkHours(hours,hours);
        var db=new PlannerStore(Path.Combine(root,"planner.json"));
        db.Save(new PlannerAppointment{Title="가상 고객 검토",Day=PlannerStore.DayKey(day),StartsAt="12:00",EndsAt="12:45",Category=WorkCategory.Meeting});
        var work=new PlannerTask{Title="가상 회로도 검토",DueDay=PlannerStore.DayKey(day),DueTime="17:00"};
        db.Save(work);
        var archive=new FolderArchive(Path.Combine(root,"archive"));
        string notice="";
        using(var cloud=new CloudLibrary(app.Dispatcher,root))
        using(var fx=new ExchangeRateFeed(Path.Combine(root,"fx.json"),new Offline()))
        using(var tray=new Forms.NotifyIcon())
        using(var reminder=new ReminderClock(Path.Combine(root,"reminders.json"),db,cloud,tray,null,()=>new DateTimeOffset(now),(title,body)=>notice=body,prefs))
        using(var board=new DashboardView(cloud,db,prefs,new PlannerEditor(db,prefs),archive,fx,delegate{},delegate{},delegate{},currentTime:()=>now))
        {
            var win=new Window{Content=board,Width=1150,Height=660};
            WindowProbe.Isolate(win);
            win.Show();
            WindowProbe.Idle();
            var trayMenu=reminder.Menu();
            try {trayMenu.DropDownItems.Cast<Forms.ToolStripItem>().Single(i=>i.Text=="오늘 요약 지금 보기").PerformClick();}finally{trayMenu.Dispose();}
            var task=WindowProbe.Named<Button>(board,work.Title+" 수정");
            var action=task.ContextMenu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"빈 시간에 1시간 잡기"));
            action.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WindowProbe.Idle();
            var block=new PlannerStore(Path.Combine(root,"planner.json")).Events.Single(e=>e.Title=="집중 · "+work.Title);
            Check(notice.Contains("빈 1시간 13:00") && block.Start==day.AddHours(13) && block.End==day.AddHours(14),
                "actual tray summary and desktop task action agree and persist the 13:00–14:00 block");
            var two=WindowProbe.Named<Button>(board,work.Title+" 수정").ContextMenu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"빈 시간에 2시간 잡기"));
            two.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WindowProbe.Idle();
            Check(db.Events.Any(e=>e.Title==block.Title && e.Start==day.AddHours(14) && e.End==day.AddHours(16)),
                "two-hour menu respects the block just saved and the deadline");
            win.Close();
        }
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var root=Path.Combine(args[0],"work-hours");
            Directory.CreateDirectory(root);
            Ranges();
            Settings(root);
            Desktop(root,app);
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
