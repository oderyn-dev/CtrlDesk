using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using CtrlDesk;

internal static class MeetingOptionsChecks
{
    private static readonly DateTime Day = new DateTime(2026,12,7);
    private static readonly TimeZoneInfo VN = TimeZoneInfo.FindSystemTimeZoneById(AppointmentTime.BacNinh);
    private static readonly TimeZoneInfo KR = TimeZoneInfo.FindSystemTimeZoneById(AppointmentTime.Seoul);
    private static readonly CalendarEntry[] Empty = new CalendarEntry[0];
    private static DateTime Utc(DateTime vn) { return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(vn,DateTimeKind.Unspecified), VN); }
    private static DateTime V(double hour) { return Utc(Day.AddHours(hour)); }
    private static void Check(bool ok,string name)
    { if (!ok) throw new Exception(name); Console.WriteLine("PASS "+name); }
    private static DateTime[] Find(DesktopSize s,params CalendarEntry[] events)
    { return MeetingOptions.Find(Day,new DateTimeOffset(V(0)),s,VN,events); }

    private static void Model(string root)
    {
        var settings = new DesktopSize();
        var empty = Find(settings);
        Check(empty.Length==50 && empty.SequenceEqual(empty.Distinct().OrderBy(x=>x)) && empty.All(x=>x.Kind==DateTimeKind.Utc),
            "seven dates, fifty distinct thirty-minute options in common office hours");
        Check(empty.Contains(V(8.5)) && empty.Contains(V(15)) && !empty.Contains(V(15.5)) &&
            !empty.Contains(V(10)) && !empty.Contains(V(10.5)) && !empty.Contains(V(12)) && !empty.Contains(V(12.5)),
            "both offices' lunches and earlier Seoul closing are excluded");
        Check(MeetingOptions.Find(Day,new DateTimeOffset(V(9).AddSeconds(1)),settings,VN,Empty).First()==V(9.5) &&
            MeetingOptions.Find(Day,new DateTimeOffset(V(0).AddDays(7)),settings,VN,Empty).Length==0,
            "current instant rounds forward and an entirely past week has no options");
        var late = new CalendarEntry {Start=Day.AddDays(-1).AddHours(23),End=Day.AddHours(9.25),
            SourcePrivate=true,Title="가상 고객사",Location="가상 보안실"};
        var family = new CalendarEntry {Start=Day.AddHours(13.25),End=Day.AddHours(14.25),Activity=DesignActivity.Family,Title="가상 가족 약속"};
        var stillFree = Find(settings,late,family);
        Check(stillFree.First()==V(9.5) && !stillFree.Contains(V(13)) && !stillFree.Contains(V(14)) && stillFree.Contains(V(14.5)),
            "private overnight appointment and family event block every intersecting slot on the desktop");
        var ends = new CalendarEntry {Start=Day.AddHours(8),End=Day.AddHours(8.5)};
        Check(Find(settings,ends).Contains(V(8.5)) && !Find(settings,new CalendarEntry {Start=Day.AddHours(8.5),End=Day.AddHours(8.5)}).Contains(V(9)),
            "touching endpoints are free and a start-only appointment reserves the normal assumed hour");
        var all = new CalendarEntry {AllDay=true,Start=Day,End=Day.AddDays(2),Activity=DesignActivity.Family,IsLocal=true};
        Check(Find(settings,all).First()==V(8.5).AddDays(2),"private all-day travel covers both whole dates");
        all.ShowAsFree=true;
        var note = new CalendarEntry {IsLocal=true,Category=WorkCategory.Note,Start=Day,End=Day.AddDays(1),AllDay=true,Activity=DesignActivity.Social};
        var task = new CalendarEntry {IsTask=true,Start=Day,End=Day.AddDays(1)};
        var week = new CalendarEntry {WeekOnly=true,Start=Day,End=Day.AddDays(7)};
        Check(Find(settings,all,note,task,week).SequenceEqual(empty), "free or declined appointments, notes, to-dos and unspecified weekdays do not block proposals");
        var off=new WorkPattern().Copy();
        off.Dates[PlannerStore.DayKey(Day)]=false;
        var partner=new WorkPattern().Copy();
        partner.LunchStart="14:00";
        partner.LunchEnd="15:00";
        partner.End="16:00";
        var custom=new DesktopSize {HomeCity="1591449",HomeHours=off,TravelCity="1835848",TravelHours=partner,WeatherMode="trip"};
        Check(Find(custom).First()==V(8.5).AddDays(1) && !Find(custom).Contains(V(14).AddDays(1)) && Find(custom).Contains(V(10).AddDays(1)),
            "Vietnam day off and Seoul custom lunch and closing apply independently of travel mode");
        var sat=PlannerStore.DayKey(Day.AddDays(5));
        off.Dates[sat]=true;
        Check(!Find(custom).Contains(V(8.5).AddDays(5)),"one office working on Saturday is insufficient");
        partner.Dates[sat]=true;
        Check(Find(custom).Contains(V(8.5).AddDays(5)), "both Saturday working overrides enable overlap");
        var reverse=new DesktopSize{HomeCity="1835848",HomeHours=partner,TravelCity="1591449",TravelHours=off};
        Check(Find(custom).SequenceEqual(Find(reverse)), "home and trip can represent either country");
        var christmas=new DateTime(2026,12,25);
        Func<DateTime[]> dec=()=>MeetingOptions.Find(christmas,new DateTimeOffset(Utc(christmas)),custom,VN,Empty);
        Check(dec().All(x=>MeetingOptions.Vietnam.Local(x).Date!=christmas),"Korean public holiday closes shared availability regardless of display settings");
        partner.Dates[PlannerStore.DayKey(christmas)]=true;
        Check(dec().Contains(Utc(christmas.AddHours(9))),"a confirmed working date overrides the same country's public holiday");
        var pinned=new CalendarEntry {Start=Day.AddHours(13),End=Day.AddHours(14),TimeZoneId=AppointmentTime.Seoul,Title="가상 본사"};
        Func<TimeZoneInfo,DateTime[]> inZone=zone=>MeetingOptions.Find(Day,new DateTimeOffset(V(0)),settings,zone,new[]{AppointmentTime.Project(pinned,zone)});
        Check(inZone(VN).SequenceEqual(inZone(KR)) && inZone(VN).SequenceEqual(inZone(TimeZoneInfo.Utc)) && !inZone(VN).Contains(V(11)),
            "Seoul-anchored appointment rules out the same instant on VN, KR and UTC desktops");
        var ics="BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//QA//EN\r\nBEGIN:VEVENT\r\nUID:demo\r\nDTSTART:20261207T063000Z\r\nDTEND:20261207T070000Z\r\nSUMMARY:Private fixture\r\nEND:VEVENT\r\nEND:VCALENDAR";
        var fromFeed=ICalendarReader.Read(ics,"https://example.invalid/fiction.ics",Day);
        Check(fromFeed[0].StartUtc==V(13.5) && fromFeed[0].EndUtc==V(14) &&
            !MeetingOptions.Find(Day,new DateTimeOffset(V(0)),settings,TimeZoneInfo.Utc,fromFeed).Contains(V(13.5)),
            "absolute ICS times survive a desktop zone change without another fetch");
        var local=new CalendarEntry {Start=Day.AddHours(9),End=Day.AddHours(9.5)};
        Check(!MeetingOptions.Find(Day,new DateTimeOffset(V(0)),settings,VN,new[]{local}).Contains(V(9)) &&
            MeetingOptions.Find(Day,new DateTimeOffset(V(0)),settings,KR,new[]{local}).Contains(V(9)),
            "an intentionally floating local appointment follows the selected PC clock");
        var db=new PlannerStore(Path.Combine(root,"weekly.json"),()=>VN);
        db.Save(new PlannerAppointment {Title="가상 주간 회의",Day=PlannerStore.DayKey(Day.AddDays(-7)),StartsAt="08:30",EndsAt="09:30",Repeat=RecurringPlan.Weekly});
        Check(!Find(settings,db.EventsBetween(Day,Day.AddDays(6))).Contains(V(9)), "a recurring occurrence blocks its actual window");
        var proposal=MeetingOptions.Share(new[]{V(9.5).AddDays(1),V(8.5),V(8.5)});
        Check(proposal=="박닌 2026.12.07 (월) 08:30–09:00  /  서울 2026.12.07 (월) 10:30–11:00"+Environment.NewLine+
            "박닌 2026.12.08 (화) 09:30–10:00  /  서울 2026.12.08 (화) 11:30–12:00", "selected instants alone produce dated Korean text in chronological order");
        var midnight=MeetingOptions.Share(new[]{Utc(new DateTime(2026,12,31,23,45,0))});
        Check(midnight.Contains("2027.01.01 00:15") && midnight.Contains("서울 2027.01.01"), "both dates are explicit across midnight and year boundaries");
    }

    private static void UI(string root)
    {
        var settings=new DesktopSize();
        var entries=Empty;
        var now=new DateTimeOffset(V(0));
        string fault=null;
        Func<DateTime[]> read=()=>MeetingOptions.Find(Day,now,settings,VN,entries);
        var window=new MeetingOptionsWindow(Day,read,()=>fault);
        WindowProbe.Isolate(window);
        window.Show();
        WindowProbe.Idle();
        int writes=0;
        string clipboard="previous value";
        window.CopyText=text=>{writes++;clipboard=text;};
        Func<CheckBox[]> rows=()=>WindowProbe.All<CheckBox>(window).ToArray();
        Func<string,bool> says=text=>WindowProbe.All<TextBlock>(window).Any(t=>t.Text.Contains(text));
        Func<Button> copy=()=>WindowProbe.All<Button>(window).Single(b=>Equals(b.Content,"후보 복사"));
        Check(rows().Length==15 && !copy().IsEnabled,"compact view offers early, middle and late times across five days");
        WindowProbe.Click(window,"모든 시간 보기");
        Check(rows().Length==50 && !copy().IsEnabled,"all other viable times are one action away");
        rows().First(c=>Equals(c.Tag,V(8.5))).IsChecked=true;
        rows().First(c=>Equals(c.Tag,V(9))).IsChecked=true;
        rows().First(c=>Equals(c.Tag,V(8.5).AddDays(1))).IsChecked=true;
        WindowProbe.Click(window,"후보 복사");
        Check(writes==1 && clipboard==MeetingOptions.Share(new[]{V(8.5),V(9),V(8.5).AddDays(1)}) && says("3개 후보를 복사"),
            "three choices across two days copy immediately without changing appointments");
        WindowProbe.Click(window,"간략히 보기");
        Check(rows().Length==16 && rows().Count(c=>c.IsChecked==true)==3,"a selected non-representative time stays visible when collapsing");
        WindowProbe.Snap(window,root,"meeting-options-1.8.18");
        entries=new[]{new CalendarEntry {Title="가상 비밀 가족",Location="가상 고객 주소",Start=Day.AddHours(8),End=Day.AddHours(9),Activity=DesignActivity.Family}};
        WindowProbe.Click(window,"후보 복사");
        Check(writes==1 && rows().Count(c=>c.IsChecked==true)==2 && says("다시 누르세요"),"appointment arriving immediately before copy blocks the stale selection");
        ApplicationCommands.Copy.Execute(null,window);
        Check(writes==2 && !clipboard.Contains("가상") && !clipboard.Contains("08:30–09:00  /  서울 2026.12.07") && !says("가상"),
            "keyboard Copy command emits remaining chosen times without private titles, locations or customers");
        window.Width=320;
        window.Height=310;
        WindowProbe.Idle();
        Check(WindowProbe.InClientArea(window,copy()) && WindowProbe.All<TextBlock>(rows()[0]).All(t=>t.ActualWidth+1>=t.DesiredSize.Width),
            "narrow Windows picker keeps both clocks readable and its copy action in view");
        window.CopyText=delegate{throw new ExternalException();};
        WindowProbe.Click(window,"후보 복사");
        Check(says("클립보드가 사용 중") && copy().IsEnabled && rows().Count(c=>c.IsChecked==true)==2,"clipboard contention keeps selections available to retry");
        now=new DateTimeOffset(V(0).AddDays(7));
        window.Refresh();
        Check(rows().Length==0 && !copy().IsEnabled && says("비는 30분이 없습니다"), "expired week has an explicit empty state and cannot copy old times");
        fault="구독 일정을 다시 읽어 주세요.";
        window.Refresh();
        Check(says(fault) && !says("비는 30분이 없습니다"), "unavailable calendar data has its own state");
        var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        window.RaiseEvent(e);
        WindowProbe.Idle();
        Check(!window.IsVisible && writes==2,"Escape closes without changing clipboard contents");
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Model(args[0]);
            UI(args[0]);
            app.Shutdown();
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
