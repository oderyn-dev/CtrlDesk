using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CtrlDesk;

internal static class RepeatScopeChecks
{
    private const string Series = "weekly-design";
    private static readonly DateTime Dec4 = new DateTime(2026,12,4);
    private static readonly DateTime Dec10 = Dec4.AddDays(6), Dec11 = Dec4.AddDays(7), Dec18 = Dec4.AddDays(14),
        Dec25 = Dec4.AddDays(21), Jan1 = Dec4.AddDays(28), Jan8 = Dec4.AddDays(35);
    private static readonly TimeZoneInfo Hanoi = TimeZoneInfo.FindSystemTimeZoneById(AppointmentTime.BacNinh);
    private static int assertions;
    private static string snapshots;

    private static void Check(bool result,string purpose)
    { if(!result)throw new InvalidOperationException(purpose); assertions++; }
    private static string Key(DateTime day) { return PlannerStore.DayKey(day); }
    private static string Id(DateTime day) { return RecurringPlan.OccurrenceId(Series,day); }
    private static PlannerAppointment Weekly()
    {
        return new PlannerAppointment { Id=Series,Title="가상 설계 회의",Day=Key(Dec4),StartsAt="09:30",EndsAt="10:30",
            Category=WorkCategory.Meeting,Activity=DesignActivity.CustomerMeeting,Repeat=RecurringPlan.Weekly,RepeatUntil="2027-01-29",
            ExcludedDays=new[]{"2026-12-25"}, Place="합성 검토실" };
    }

    private static void CalendarEdges()
    {
        var a = Weekly();
        var last = RepeatScopePreview.For(a,new DateTime(2027,1,29),RepeatScope.Following,Hanoi);
        Check(last.Dates.Contains("2027.1.29") && !last.Dates.Contains("…") && !last.Detail.Contains("12.25"),"finite final occurrence");
        var excluded = RepeatScopePreview.For(a,Dec25,RepeatScope.One,Hanoi);
        Check(excluded.Dates.Contains("남은 회차가 없습니다"),"excluded occurrence is never offered");
        a.RepeatUntil=null;
        Check(RepeatScopePreview.For(a,Dec18,RepeatScope.Following,Hanoi).Detail.Contains("종료일 없음"),"open-ended weekly summary");
        a.Day="2027-01-31";
        a.Repeat=RecurringPlan.MonthlyDate;
        a.ExcludedDays=null;
        var month=RepeatScopePreview.For(a,PlannerStore.ParseDay(a.Day),RepeatScope.All,Hanoi);
        Check(month.Dates.Contains("1.31") && month.Dates.Contains("3.31") && month.Dates.Contains("5.31") &&
            !month.Dates.Contains("2.28") && !month.Dates.Contains("4.30"),"31st only skips short months");
        a.Day="2028-01-31";
        a.Repeat=RecurringPlan.MonthEnd;
        var leap=RepeatScopePreview.For(a,PlannerStore.ParseDay(a.Day),RepeatScope.All,Hanoi);
        Check(leap.Dates.Contains("1.31") && leap.Dates.Contains("2.29") && leap.Dates.Contains("3.31"),"leap-year month end");
        a.Repeat=RecurringPlan.Monthly;
        Check(RepeatScopePreview.For(a,PlannerStore.ParseDay(a.Day),RepeatScope.All,Hanoi).Dates.Contains("2.29"),
            "legacy monthly policy retains February 29");
        a=Weekly();
        a.Repeat=RecurringPlan.Weekdays;
        a.ExcludedDays=null;
        var working=RepeatScopePreview.For(a,Dec4,RepeatScope.All,Hanoi);
        Check(working.Dates.Contains("12.4") && working.Dates.Contains("12.7") && working.Dates.Contains("12.8") &&
            !working.Dates.Contains("12.5") && !working.Dates.Contains("12.6"),"weekday dates skip the weekend");
        a=Weekly();
        a.TimeZoneId=AppointmentTime.Seoul;
        a.StartsAt="00:30";
        a.EndsAt="01:00";
        var korea=RepeatScopePreview.For(a,Jan1,RepeatScope.One,Hanoi);
        Check(korea.Dates.Contains("2027.1.1") && korea.Detail.Contains("서울 기준") && korea.Detail.Contains("2026.12.31"),
            "Seoul January 1 maps to previous date and year on the Bac Ninh desktop");
        a.TimeZoneId=AppointmentTime.BacNinh;
        a.StartsAt="23:30";
        a.EndsAt="23:45";
        var vietnam=RepeatScopePreview.For(a,Dec18,RepeatScope.One,TimeZoneInfo.FindSystemTimeZoneById(AppointmentTime.Seoul));
        Check(vietnam.Detail.Contains("박닌 기준") && vietnam.Detail.Contains("12.19"),"Bac Ninh evening appears next day in Seoul");
    }

    private sealed class Fixture
    {
        internal readonly string PathName;
        internal readonly DesktopPreferences Preferences;
        internal PlannerStore Db;
        internal PlannerEditor Editor;
        internal string Detached, FirstAction, LaterAction;
        internal Fixture(string folder)
        {
            Directory.CreateDirectory(folder);
            PathName=Path.Combine(folder,"planner.json");
            Preferences=new DesktopPreferences(Path.Combine(folder,"settings.json"));
            Reopen();
            Db.Save(Weekly());
            Db.SetColor(Series,"purple");
            FirstAction=Minutes(Dec11,folder,"이동 회의록");
            LaterAction=Minutes(Dec18,folder,"범위 회의록");
        }
        internal void Reopen() { Db=new PlannerStore(PathName,()=>Hanoi); Editor=new PlannerEditor(Db,Preferences); }
        internal CalendarEntry At(DateTime day) {return Db.EventsBetween(day,day).Single();}
        internal bool Empty(DateTime day) {return !Db.EventsBetween(day,day).Any();}
        private string Minutes(DateTime day,string folder,string label)
        {
            var entry=At(day);
            var item=Db.SaveMinutes(entry,Db.Meeting(entry),label,"도면 R02 승인",label+" 후속");
            var file=Path.Combine(folder,Key(day)+".txt");
            File.WriteAllText(file,"더미 도면 R02");
            item.Files=new[]{new MeetingEvidence {FileName=Path.GetFileName(file),ArchivedPath=file,Revision="R02"}};
            Db.SaveMeeting(item);
            return Db.AddMeetingAction(item,label+" 후속",day.AddDays(2)).Id;
        }
        internal void CheckMinutes(DateTime day,string action,string name)
        {
            var entry=At(day);
            var minute=Db.Meeting(entry);
            Check(minute.EventId==entry.Id && minute.Day==Key(day) && minute.Agenda==name &&
                minute.Decisions=="도면 R02 승인" && minute.NextActions==name+" 후속",
                "meeting minutes follow the live occurrence "+name);
            Check(minute.Files.Length==1 && minute.Files[0].Revision=="R02" && File.ReadAllText(minute.Files[0].ArchivedPath)=="더미 도면 R02" &&
                minute.ActionIds.SequenceEqual(new[]{action}) && Db.Task(action).Title==name+" 후속" &&
                Db.Tasks.Count(t=>t.Id==action)==1,
                "archived evidence and original task identity preserved "+name);
        }
        internal Window Open(DateTime day,string id=null)
        {
            var before=Application.Current.Windows.Cast<Window>().ToArray();
            Check(Editor.Appointment(day,id??At(day).Id),"editor opens live row");
            var window=Application.Current.Windows.Cast<Window>().Except(before).Single();
            WindowProbe.Isolate(window);
            window.Width=350;
            window.Height=365;
            WindowProbe.Idle();
            return window;
        }

        internal void MoveOne(bool testStale)
        {
            var stale=testStale?Open(Dec11):null;
            var form=Open(Dec11);
            var scope=WindowProbe.Named<ComboBox>(form,"수정·삭제 적용 범위");
            Check(scope.SelectedIndex==(int)RepeatScope.One && Preview(form).Contains("2026.12.11") && !Preview(form).Contains("12.18"),"default to selected Friday");
            var date=WindowProbe.Named<DatePicker>(form,"날짜");
            date.BringIntoView();
            WindowProbe.Idle();
            Check(WindowProbe.InClientArea(form,date),"date field reachable in 350×365 window");
            date.SelectedDate=Dec10;
            WindowProbe.Click(form,"저장");
            Check(!form.IsVisible && Empty(Dec11) && At(Dec10).Start.Hour==9 && At(Dec10).Start.Minute==30 && At(Dec4).Id==Id(Dec4) &&
                At(Dec18).Id==Id(Dec18) && Empty(Dec25),"only December 11 moves to Thursday, December 10");
            Detached=At(Dec10).Id;
            Check(!RecurringPlan.IsRepeating(Db.Appointment(Detached).Repeat) && At(Dec10).Color=="purple",
                "detached occurrence retains category color");
            CheckMinutes(Dec10,FirstAction,"이동 회의록");
            if (stale!=null)
            {
                Check(!WindowProbe.Named<ComboBox>(stale,"수정·삭제 적용 범위").IsEnabled && !Button(stale,"저장").IsEnabled &&
                    !Button(stale,"삭제").IsEnabled && Preview(stale).Contains("다시 열어"),"stale editor cannot recreate moved row");
                WindowProbe.Click(stale,"닫기");
            }
            Check(!Editor.Appointment(Dec11,Id(Dec11)), "reopening stale occurrence id creates no editor");
            bool blocked=false;
            try {Db.EditOccurrence(Id(Dec11),Dec11,Weekly(),RepeatScope.All);} catch(PlannerInputException){blocked=true;}
            Db.EditOccurrence(Id(Dec11),Dec11,null,RepeatScope.All);
            Check(blocked && At(Dec18).Id==Id(Dec18) && Empty(Dec11),"old ids cannot edit or delete the active series");
            blocked=false;
            try {Db.EditOccurrence(Id(Dec11),Dec18,Weekly(),RepeatScope.Following);} catch(PlannerInputException){blocked=true;}
            Db.EditOccurrence(Id(Dec11),Dec18,null,RepeatScope.All);
            Check(blocked && At(Dec18).Id==Id(Dec18),"stale id paired with a different valid date cannot modify a live occurrence");
        }
    }

    private static Button Button(Window window,string label)
    { return WindowProbe.All<Button>(window).Single(b=>b.IsVisible && Equals(b.Content,label)); }
    private static string Preview(Window window) { return WindowProbe.Named<TextBlock>(window,"적용할 회차").Text; }
    private static string SetScope(Window form,RepeatScope scope)
    {
        var picker=WindowProbe.Named<ComboBox>(form,"수정·삭제 적용 범위");
        picker.SelectedIndex=(int)scope;
        WindowProbe.Idle();
        var dates=WindowProbe.Named<TextBlock>(form,"적용할 회차");
        Check(WindowProbe.InClientArea(form,picker) && WindowProbe.InClientArea(form,dates) && WindowProbe.InClientArea(form,Button(form,"저장")) &&
            WindowProbe.InClientArea(form,Button(form,"삭제")) && (int)form.ActualWidth==350 && (int)form.ActualHeight==365,
            "scope, dates, save and delete fit in 350×365 at "+scope);
        return dates.Text;
    }
    private static void ReadScopes(Fixture fixture)
    {
        var form=fixture.Open(Dec18);
        var one=SetScope(form,RepeatScope.One);
        Check(one=="2026.12.18 (금)" && !one.Contains("1.1"),"single-date preview");
        var following=SetScope(form,RepeatScope.Following);
        var detail=WindowProbe.Named<TextBlock>(form,"회차 예외와 시간대");
        Check(following.Contains("2026.12.18 (금)부터") && following.Contains("2027.1.1") && following.Contains("1.8") && following.Contains("…")
            && !following.Contains("12.25") && detail.Text.Contains("12.25") && !detail.Text.Contains("12.11") &&
            WindowProbe.InClientArea(form,detail),"following preview shows actual occurrences and only later exceptions");
        WindowProbe.Snap(form,snapshots,"12-18 이후");
        var all=SetScope(form,RepeatScope.All);
        Check(all.Contains("2026.12.4 (금)부터") && all.Contains("12.18") && all.Contains("2027.1.1") && !all.Contains("12.10") &&
            !all.Contains("12.11") && detail.Text.Contains("12.11") && detail.Text.Contains("12.25"),
            "whole series includes first date and omits detached and excluded dates");
        WindowProbe.Snap(form,snapshots,"12-18 전체");
        WindowProbe.Click(form,"닫기");
    }

    private static void SaveScopes(string root)
    {
        var fx=new Fixture(Path.Combine(root,"save"));
        fx.MoveOne(true);
        ReadScopes(fx);
        var form=fx.Open(Dec18);
        SetScope(form,RepeatScope.Following);
        WindowProbe.Named<TextBox>(form,"제목").Text="시운전 회의";
        WindowProbe.Click(form,"저장");
        string later=fx.At(Dec18).Id;
        Check(later!=Id(Dec18) && fx.At(Dec4).Title=="가상 설계 회의" && fx.At(Jan8).Title=="시운전 회의" && fx.At(Dec10).Id==fx.Detached &&
            fx.Empty(Dec25) && !fx.Editor.Appointment(Dec18,Id(Dec18)), "saving following splits once and preserves earlier and excluded dates");
        fx.CheckMinutes(Dec18,fx.LaterAction,"범위 회의록");
        form=fx.Open(Jan1);
        SetScope(form,RepeatScope.All);
        WindowProbe.Named<TextBox>(form,"제목").Text="고객사 시운전 회의";
        WindowProbe.Click(form,"저장");
        fx.Reopen();
        Check(fx.At(Dec18).Id==later && fx.At(Dec18).Title=="고객사 시운전 회의" && fx.At(Jan8).Title==fx.At(Dec18).Title &&
            fx.At(Dec4).Title=="가상 설계 회의" && fx.At(Dec10).Id==fx.Detached && fx.Empty(Dec25),
            "editing entire split series, then restarting, preserves detached and prior history");
        fx.CheckMinutes(Dec18,fx.LaterAction,"범위 회의록");
        fx.CheckMinutes(Dec10,fx.FirstAction,"이동 회의록");
    }
    private static void DeleteScope(string root,RepeatScope scope)
    {
        var fx=new Fixture(Path.Combine(root,scope.ToString()));
        fx.MoveOne(false);
        var form=fx.Open(Dec18);
        var dates=SetScope(form,scope);
        bool defaultNo;
        string question=WindowProbe.ClickDelete(form,false,out defaultNo);
        Check(defaultNo && question.Contains(dates) && question.Contains(scope==RepeatScope.All?"전체":scope==RepeatScope.Following?"이후":"이 회차") &&
            question.Contains("30일") && fx.Db.RecentlyDeleted(CalendarAudience.All).Length==0 && form.IsVisible,
            "native confirmation " + scope + ": defaultNo="+defaultNo+", rows="+fx.Db.RecentlyDeleted(CalendarAudience.All).Length+", visible="+form.IsVisible+", dates="+dates+", message="+question);
        fx.CheckMinutes(Dec18,fx.LaterAction,"범위 회의록");
        string accepted=WindowProbe.ClickDelete(form,true,out defaultNo);
        Check(defaultNo && accepted==question && !form.IsVisible && fx.Empty(Dec18) && fx.At(Dec10).Id==fx.Detached &&
            fx.Empty(Dec25) && fx.Empty(Dec4)==(scope==RepeatScope.All) && fx.Empty(Jan1)==(scope!=RepeatScope.One),
            "confirmed delete affects exactly the selected scope");
        fx.CheckMinutes(Dec10,fx.FirstAction,"이동 회의록");
        fx.Reopen();
        var deleted=fx.Db.RecentlyDeleted(CalendarAudience.All).Single();
        Check(deleted.Scope==scope && fx.Db.RestoreDeleted(deleted.Token,CalendarAudience.All),"reopen and restore selected scope");
        fx.Reopen();
        Check(fx.At(Dec4).Id==Id(Dec4) && fx.At(Dec18).Id==Id(Dec18) && fx.At(Jan8).Id==Id(Jan8) && fx.Empty(Dec11) &&
            fx.Empty(Dec25) && fx.At(Dec10).Id==fx.Detached && !fx.Db.RestoreDeleted(deleted.Token,CalendarAudience.All),
            "restore preserves independent exceptions and does not duplicate an occurrence");
        fx.CheckMinutes(Dec18,fx.LaterAction,"범위 회의록");
        fx.CheckMinutes(Dec10,fx.FirstAction,"이동 회의록");
    }
    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var root=Directory.CreateDirectory(Path.Combine(args[0],"repeat-scope-1.8.19")).FullName;
            snapshots=root;
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            CalendarEdges();
            SaveScopes(root);
            foreach (var scope in new[]{RepeatScope.One,RepeatScope.Following,RepeatScope.All}) DeleteScope(root,scope);
            app.Shutdown();
            Console.WriteLine(assertions+" recurring scope assertions passed, including native confirmation, recovery and 350x365 layout.");
            return 0;
        }
        catch(Exception ex) {Console.Error.WriteLine(ex);return 1;}
    }
}
