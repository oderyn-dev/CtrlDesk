using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CtrlDesk;

internal static class EquipmentChecks
{
    static void Check(bool b,string label){if(!b)throw new Exception(label);Console.WriteLine("PASS "+label);}
    static bool Reject(Action action){try{action();return false;}catch(PlannerInputException){return true;}}
    static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T)yield return (T)root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Visuals<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    static T Named<T>(DependencyObject root,string name) where T:FrameworkElement
    {return Visuals<T>(root).First(e=>e.IsVisible && AutomationProperties.GetName(e)==name);}
    static bool Has(DependencyObject root,string text){return Visuals<TextBlock>(root).Any(t=>t.IsVisible && (t.Text.Contains(text)||String.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r=>r.Text)).Contains(text)));}
    static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));}
    static void Click(DependencyObject root,string name){Click(Visuals<Button>(root).First(b=>b.IsVisible&&(name.Equals(b.Content)||name==AutomationProperties.GetName(b))));}
    static void Enter(TextBox b,string val){b.Text=val;b.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(b),0,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent});}
    static void Wait(int ms){var frame=new DispatcherFrame();var clock=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};clock.Tick+=delegate{clock.Stop();frame.Continue=false;};clock.Start();Dispatcher.PushFrame(frame);}
    static void Idle(){Dispatcher.CurrentDispatcher.Invoke(new Action(delegate{}),DispatcherPriority.ApplicationIdle);}
    sealed class Fake:HttpMessageHandler
    {
        internal string Url,Body;
        internal bool Auth;
        internal HttpStatusCode Status=HttpStatusCode.OK;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Url=request.RequestUri.AbsoluteUri;
            Body=request.Content==null?"":await request.Content.ReadAsStringAsync();
            Auth=request.Headers.Contains("x-api-key") && request.Headers.Contains("anthropic-version");
            const string body="{\"content\":[{\"type\":\"text\",\"text\":\"Claude response\"}]}";
            return new HttpResponseMessage(Status){Content=new StringContent(body)};
        }
    }
    [STAThread] static int Main(string[] args)
    {
        try{Directory.CreateDirectory(args[1]);if(args[0]=="model")Models(args[1]);else UiCheck(args[1],args[0]);return 0;}
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
    static void Daily(string root)
    {
        var saturday=new DateTime(2026,11,28);
        string kind,rest;
        DateTime first;
        Check(RecurringPlan.Match("매주 월 09:00 주간회의",saturday,out kind,out first,out rest)&&kind==RecurringPlan.Weekly&&first==new DateTime(2026,11,30)&&rest=="09:00 주간회의","weekly repeat starts on the next Monday");
        Check(RecurringPlan.Match("매월 31일 경비 정산",saturday,out kind,out first,out rest) && first==new DateTime(2026,12,31) &&
            RecurringPlan.Days(first,kind,null,new DateTime(2027,2,1),new DateTime(2027,3,31)).SequenceEqual(new[]{new DateTime(2027,3,31)}),
            "an explicit 31st skips February and appears on March 31");
        Check(RecurringPlan.Days(new DateTime(2026,12,31),"monthly",null,new DateTime(2027,2,1),new DateTime(2027,2,28)).Single()==new DateTime(2027,2,28) &&
            RecurringPlan.Match("매월 5일 급여 확인",saturday,out kind,out first,out rest)&&first==new DateTime(2026,12,5),
            "existing monthly records retain their short-month adjustment; an explicit fifth starts on the next fifth");
        var april = new DateTime(2027,4,10);
        Check(RecurringPlan.Match("매월 말일 본사 보고",april,out kind,out first,out rest) && first==new DateTime(2027,4,30) &&
            RecurringPlan.Days(first,kind,new DateTime(2027,6,30),april,new DateTime(2027,8,1)).SequenceEqual(new[]{
                new DateTime(2027,4,30),new DateTime(2027,5,31),new DateTime(2027,6,30)}), "month-end starts this April and honors the inclusive end date");
        Check(RecurringPlan.Days(first,kind,null,new DateTime(2028,2,1),new DateTime(2028,2,29)).Single()==new DateTime(2028,2,29) &&
            RecurringPlan.Match("매달 말일 본사 보고",new DateTime(2027,11,30),out kind,out first,out rest)&&first==new DateTime(2027,11,30),
            "month-end includes leap day and a reference date already on the last day");
        var monthlyPath=Path.Combine(root,"month-end.json");
        var months=new PlannerStore(monthlyPath);
        var report=new PlannerAppointment{Title="본사 보고",Day="2027-04-10",EndDay="2027-04-11",StartsAt="16:00",EndsAt="09:00",Repeat=RecurringPlan.MonthEnd};
        months.Save(report);
        var restored=new PlannerStore(monthlyPath).Appointment(report.Id);
        Check(restored.Day=="2027-04-30" && restored.EndDay=="2027-05-01" && restored.Repeat==RecurringPlan.MonthEnd &&
            PlannerStore.Expand(restored,april).Any(e=>e.Start==new DateTime(2027,5,31,16,0,0)&&e.End==new DateTime(2027,6,1,9,0,0)),
            "saving and reopening a month-end meeting preserves the rule and its overnight duration");
        var may=new DateTime(2027,5,31);
        var linked=new MeetingRecord{EventId=RecurringPlan.OccurrenceId(restored.Id,may),Day=PlannerStore.DayKey(may),Title=restored.Title,Project="가상 월말"};
        months.SaveMeeting(linked);
        var movedMonth=restored.Copy();
        movedMonth.Day="2027-05-10";
        movedMonth.EndDay="2027-05-11";
        months.EditOccurrence(restored.Id,new DateTime(2027,4,30),movedMonth,RepeatScope.All);
        Check(months.Appointment(restored.Id).Day=="2027-05-31" && months.Meetings.Single().Day=="2027-06-30" &&
            months.Meetings.Single().EventId==RecurringPlan.OccurrenceId(restored.Id,new DateTime(2027,6,30)),
            "moving a month-end series shifts its linked meeting by a calendar month, including a shorter destination month");
        Check(RecurringPlan.Match("평일 08:30 조회",saturday,out kind,out first,out rest)&&first==new DateTime(2026,11,30)&&
            RecurringPlan.Days(first,kind,null,first,first.AddDays(6)).Count()==5&&!RecurringPlan.Match("평일 근무표 작성",saturday,out kind,out first,out rest)&&
            !RecurringPlan.Match("매주",saturday,out kind,out first,out rest),"weekday repeat needs a time and a title");
        var p=new PlannerStore(Path.Combine(root,"repeat.json"));
        p.AddQuickTask("매주 월 09:00 주간회의 @3층 회의실");
        var weekly=p.Events.Where(e=>e.Title=="주간회의").ToArray();
        Check(weekly.Length>=50&&weekly.All(e=>e.Start.DayOfWeek==DayOfWeek.Monday&&e.Start.TimeOfDay==new TimeSpan(9,0,0)&&e.Location=="3층 회의실")&&
            weekly.Select(e=>RecurringPlan.SeriesId(e.Id)).Distinct().Count()==1&&weekly.Select(e=>e.Id).Distinct().Count()==weekly.Length,"repeating appointment stored once and expanded");
        var series=p.Appointment(weekly[3].Id);
        p.Save(new PlannerAppointment{Id=weekly[3].Id,Title=series.Title,Day=series.Day,StartsAt=series.StartsAt,Category=series.Category,
            Repeat=RecurringPlan.Weekly,RepeatUntil=PlannerStore.DayKey(PlannerStore.ParseDay(series.Day).AddDays(21))});
        Check(p.Events.Count(e=>e.Title=="주간회의")==4&&new PlannerStore(Path.Combine(root,"repeat.json")).Events.Count(e=>e.Title=="주간회의")==4,"editing an occurrence edits the series and its end date");
        Check(Reject(()=>p.Save(new PlannerAppointment{Title="역순",Day="2026-12-10",Repeat=RecurringPlan.Daily,RepeatUntil="2026-12-01"})),"repeat end before start rejected");
        p.DeleteAppointment(p.Events.First(e=>e.Title=="주간회의").Id);
        Check(!p.Events.Any(e=>e.Title=="주간회의"),"deleting an occurrence deletes the series");

        var range=QuickPlan.Read("내일 오후 2시~3시 고객사 회의 @본사",saturday,false);
        Check(range.Day==saturday.AddDays(1)&&range.Input.Time=="14:00"&&range.End=="15:00"&&range.Location=="본사"&&range.Input.Title=="고객사 회의","spoken time range and place");
        Check(QuickPlan.Read("09:30~10:30 설계 회의",saturday,true).End=="10:30"&&QuickPlan.Read("10:00 ~ 11:30 검토",saturday,true).End=="11:30"&&
            QuickPlan.Read("3시 미팅",saturday,true).Input.Time=="15:00"&&QuickPlan.Read("오전 9시 반 조회",saturday,true).Input.Time=="09:30","clock forms");
        Check(QuickPlan.Read("12/3 도면 회신",saturday,false).Day==new DateTime(2026,12,3)&&QuickPlan.Read("1월 5일 시운전",saturday,false).Day==new DateTime(2027,1,5)&&
            QuickPlan.Read("11/20 회의록 정리",saturday,false).Day==new DateTime(2026,11,20)&&QuickPlan.Read("3.3 kW 부하 검토",saturday,false).Day==null&&
            QuickPlan.Read("3시간 작업",saturday,true).Input.Time=="","month and day without false times");
        var quick=new PlannerStore(Path.Combine(root,"quick.json"));
        quick.AddQuickTask("다음 주 화요일 13:00~14:30 고객사 회의 @본사");
        quick.AddQuickTask("내일 배선도 회신 @Minh");
        var meeting=quick.Events.Single();
        Check(meeting.End-meeting.Start==TimeSpan.FromMinutes(90)&&meeting.Location=="본사"&&quick.Tasks.Single().Title=="배선도 회신 @Minh","quick input keeps end, place, and task mentions");

        var now=new DateTime(2026,11,30,8,55,0);
        var monday=now.Date;
        var events=new[]{
            new CalendarEntry{Id="a",Title="주간회의",Start=monday.AddHours(9),End=monday.AddHours(10),Location="3층"},
            new CalendarEntry{Id="b",Title="메모",Start=monday.AddHours(9),End=monday.AddHours(9),IsLocal=true,Category=WorkCategory.Note},
            new CalendarEntry{Id="c",Title="출장",Start=monday,End=monday.AddDays(1),AllDay=true},
            new CalendarEntry{Id="d",Title="고객사 회의",Start=monday.AddHours(10),End=monday.AddHours(11)}};
        var tasks=new[]{new TodoEntry{Id="t",Title="견적 회신",Due=monday,DueTime=new TimeSpan(9,5,0)},new TodoEntry{Id="u",Title="지난 일",Due=monday.AddDays(-2)}};
        var shown=new HashSet<string>();
        var due=Reminders.Due(events.Concat(Reminders.Deadlines(tasks)),now,10,shown);
        Check(due.Length==2&&due[0].Title=="주간회의"&&due[1].Title=="견적 회신 마감"&&Reminders.Message(due,now).Contains("09:00 주간회의 · 5분 후 @3층")&&
            Reminders.Due(events,now,10,shown).Length==0&&Reminders.Due(events,now,0,new HashSet<string>()).Length==0,"reminders fire once for timed items only");
        var brief=Reminders.Briefing(events,tasks,now.AddMinutes(-60));
        Check(brief.Contains("오늘 일정 3건")&&brief.Contains("종일 출장")&&brief.Contains("마감 지난 할 일 1건")&&brief.Contains("빈 1시간 11:00"),"morning briefing");
        Check(FreeTime.Find(events,monday.AddHours(8),TimeSpan.FromMinutes(30),null)==monday.AddHours(8.5)&&
            FreeTime.Find(events,monday.AddHours(8),TimeSpan.FromHours(1),null)==monday.AddHours(11)&&
            FreeTime.Find(events,monday.AddHours(8.75),TimeSpan.FromHours(2),null)==monday.AddHours(13)&&
            FreeTime.Find(events,saturday,TimeSpan.FromMinutes(30),null)==monday.AddHours(8.5)&&
            FreeTime.Find(events,monday.AddHours(9),TimeSpan.FromHours(2),monday.AddHours(12))==null,"free time skips meetings, lunch, weekends and deadlines");
    }
    static void Models(string root)
    {
        var exchange=new ExchangeQuote{DongPerWon=20};
        Check(exchange.ConvertAmount("1000000",false)=="1,000,000동 ≈ 50,000원" && exchange.ConvertAmount("1000000",true)=="1,000,000원 ≈ 20,000,000동","bare numeric in both source currencies");
        Check(exchange.ConvertAmount("1,000,000",false)==exchange.ConvertAmount("1000000",false) && Reject(()=>exchange.ConvertAmount("5원",false))&&Reject(()=>exchange.ConvertAmount("1,00",true)),"optional thousands separators and fixed direction");
        var today=new DateTime(2026,11,28);
        var t=QuickPlan.Read("다음 주 화요일 09:30 고객사 회의",today,false);
        Check(t.Day==new DateTime(2026,12,1)&&t.Input.Time=="09:30"&&t.Input.Title=="고객사 회의"&&!t.WeekOnly,"next Tuesday with time across month");
        Check(QuickPlan.Read("다음주 고객사 회의",today,false).WeekOnly && QuickPlan.Read("내일 회의",today,false).Day==today.AddDays(1),"unscheduled next week and tomorrow");
        Check(QuickPlan.Read("다음 주 월요일 회의",new DateTime(2026,12,31),false).Day==new DateTime(2027,1,4),"year boundary");
        var path=Path.Combine(root,"planner.json");
        var p=new PlannerStore(path);
        p.AddQuickAppointment(today,"커넥터 사양 확인");
        p.RenameMemo(p.Events.Single().Id,"커넥터 개정 B");
        p.SetColor(p.Events.Single().Id,"red");
        p.RenameMemo(p.Events.Single().Id,"커넥터 개정 C");
        Check(p.Events.Single().Color=="red"&&new PlannerStore(path).Events.Single().Color=="red","a chosen colour stays through edits and reloads");
        p.SetColor(p.Events.Single().Id,null);
        Check(p.Events.Single().Color==null,"the default colour clears the choice");
        p.RenameMemo(p.Events.Single().Id,"커넥터 개정 B");
        p.AddQuickTask("다음 주 고객사 회의");
        p.AddQuickTask("다음 주 화요일 09:30 고객사 회의");
        p.AddQuickTask("내일 회의 자료 준비");
        var reloaded=new PlannerStore(path);
        Check(reloaded.Events.Any(e=>e.Category==WorkCategory.Note&&e.Title=="커넥터 개정 B")&&reloaded.Tasks.Single().Title=="회의 자료 준비","memo persistence, meeting preparation is a task");
        var unscheduled=reloaded.Events.Single(e=>e.WeekOnly);
        Check(!unscheduled.OccursOn(unscheduled.Start.Date)&&unscheduled.DateLabel.Contains("미정")&&reloaded.Events.Any(e=>e.Category==WorkCategory.Meeting&&!e.WeekOnly),"week-only does not imply a Monday appointment");
        var holidays=new[]{new DateTime(2026,6,3),new DateTime(2027,2,9),new DateTime(2027,7,19)};
        Check(holidays.All(d=>CalendarHolidays.Name(d,false).Length>0)&&CalendarHolidays.Name(new DateTime(2026,11,24),true)=="문화의 날"&&
            CalendarHolidays.Name(new DateTime(2027,7,27),true)=="보훈의 날"&&CalendarHolidays.Name(new DateTime(2026,7,27),true)==""&&
            CalendarHolidays.Name(new DateTime(2027,2,6),true)=="뗏"&&CalendarHolidays.Name(new DateTime(2027,2,6),false)!="","KR, VN and overlapping holidays plus effective year");
        var layout=Path.Combine(root,"legacy-layout.json");
        File.WriteAllText(layout,"{\"Width\":1589,\"EventTextSize\":11}");
        var prefs=new DesktopPreferences(layout);
        Check(prefs.Size.Width==1589 && prefs.Size.WeeksBefore==2 && prefs.Size.VietnamHolidays && prefs.Size.KoreanHolidays,"existing size, new range and holidays defaults");
        var psu=MachineSizing.Supply(1.2,24,30,8,2.4,.4,20,100);
        Check(psu.Value.Contains("G12024")&&psu.Detail.Contains("3.744")&&MachineSizing.Supply(1.2,24,30,8,2.4,.4,20,50).Value.Contains("G24024")&&
            MachineSizing.Supply(25,0,0,0,0,0,0,100).Value.Contains("초과"),"SMPS model, nameplate, derating and out of table");
        Check(Reject(()=>MachineSizing.Supply(1,1.5,30,0,0,0,0,100)),"fractional sensor quantities rejected");
        Check(MachineSizing.Servo(.1,.1,1500,.2,1,.2,.2,0).Value.StartsWith("HG-KR053")&&MachineSizing.Servo(5,10,3000,.02,1,.02,0,15).Value.Contains("없음")&&
            Reject(()=>MachineSizing.Servo(.1,.1,4000,.1,.2,.1,0,0)),"servo peak, RMS, inertia and supported speed");
        Check(MachineSizing.Roll(40,200,30,5,90).Value.Contains("0.8889")&&MachineSizing.Screw(150,10,200,1,90).Value.Contains("1,200 rpm"),"lamination roller and screw units");
        Check(MachineSizing.Detection(8,5,30,1,1,2,4).Detail.Contains("9 ms")&&MachineSizing.Detection(1,1,60,1,1,2,4).Value.Contains("누락"),"photodetector ON and OFF worst-case budgets");
        Check(MachineSizing.Analog(12,4,20,150,50,0,4000).Value=="100 mm"&&Reject(()=>MachineSizing.Analog(25,4,20,0,100,0,4000))&&
            MachineSizing.Safety(15,12,8,150).Value=="185 ms","calibrated distance, out of range and safety signal timing");
        var reply=AssistantContext.Read("정리했어요.\n```harugyeol\n[{\"type\":\"event\",\"title\":\"고객사 회의\",\"date\":\"2026-12-01\",\"start\":\"9:30\",\"end\":\"10:30\"},{\"type\":\"task\",\"title\":\"배선도 회신\",\"date\":\"2026-12-04\"},{\"type\":\"task\",\"title\":\"날짜 없음\",\"date\":\"다음 주\"}]\n```");
        Check(reply.Text=="정리했어요." && reply.Drafts.Length==2 && reply.Drafts[0].Start=="09:30" && reply.Drafts[0].End=="10:30" &&
            reply.Drafts[1].Kind==DraftKind.Task && reply.Problem!=null,"assistant drafts parsed exactly and ambiguous dates dropped");
        var draftPlanner=new PlannerStore(Path.Combine(root,"drafts.json"));
        AssistantContext.Register(draftPlanner,reply.Drafts[0]);
        AssistantContext.Register(draftPlanner,reply.Drafts[0]);
        AssistantContext.Register(draftPlanner,reply.Drafts[1]);
        Check(draftPlanner.Events.Count(e=>e.Title=="고객사 회의"&&!e.AllDay)==1 && draftPlanner.Tasks.Count(x=>x.Title=="배선도 회신")==1,"draft registers once into the calendar");
        var context=AssistantContext.Build(draftPlanner,new DateTime(2026,11,30),AssistantScope.ThisWeek|AssistantScope.OpenTasks);
        Check(context.Contains("12/1(화) 09:30~10:30 고객사 회의") && context.Contains("배선도 회신") && AssistantContext.Build(draftPlanner,new DateTime(2026,11,30),AssistantScope.None)=="","selected calendar scope only");
        var pasted=CapacityReview.Parse(CapacityReview.Example);
        Check(pasted.Rows.Length==4 && pasted.Rows[0].Basis==PowerBasis.OutputKw && pasted.Rows[0].Quantity==2 && pasted.Rows[1].Basis==PowerBasis.InputKw,"pasted load list with header");
        var bare=CapacityReview.Parse("모터,7.5,2\n히터,5");
        Check(bare.Rows.Length==2 && bare.Rows[1].Quantity==1 && bare.Notes.Any(n=>n.Contains("0.9")),"headerless list uses defaults and says so");
        var cond=new CapacityConditions();
        var cap=CapacityReview.Evaluate(pasted.Rows,cond);
        Check(cap.Load.Trip>0 && cap.Cable!=null && cap.Drop.Choice.Percent<=cond.DropLimit,"capacity chain reaches breaker and cable");
        var review=CapacityReview.Compare(cap,new LocalFigures{Trip=cap.Load.Trip,CableSq=CapacityReview.Area(cap.Cable.Size),Amps=cap.Load.DesignAmps/2},cond);
        Check(!review.Single(f=>f.Item=="메인 차단기").Differs && !review.Single(f=>f.Item=="케이블").Differs && review.Single(f=>f.Item=="설계전류").Differs,"only differing local figures are flagged");
        Check(CapacityReview.Summary(pasted,cap,cond,review).Contains("검토 의견 (1건)"),"copyable review summary");
        Daily(root);
        Check(LunarCalendar.Date(new DateTime(2026,11,30))=="10.22"&&LunarCalendar.Date(new DateTime(2026,2,17))=="1.1"&&LunarCalendar.Date(new DateTime(2025,7,25))=="윤6.1"&&
            LunarCalendar.Date(new DateTime(2025,8,23))=="7.1","Korean lunar dates including a leap month");
        Check(LunarCalendar.SolarTerm(new DateTime(2026,12,7))=="대설"&&LunarCalendar.SolarTerm(new DateTime(2026,12,22))=="동지"&&LunarCalendar.SolarTerm(new DateTime(2026,2,4))=="입춘"&&
            LunarCalendar.SolarTerm(new DateTime(2026,3,20))=="춘분"&&LunarCalendar.SolarTerm(new DateTime(2026,12,6))==""&&LunarCalendar.SolarTerm(DateTime.SpecifyKind(new DateTime(2026,12,7),DateTimeKind.Local))=="대설"&&
            Enumerable.Range(0,365).Count(i=>LunarCalendar.SolarTerm(new DateTime(2026,1,1).AddDays(i)).Length>0)==24,"24 solar terms in Korean time");
        var weekly=new FolderArchive(Path.Combine(root,"weekly")){ByWeek=true};
        Check(weekly.FolderPath(new DateTime(2026,11,26))==weekly.FolderPath(new DateTime(2026,11,29))&&
            weekly.FolderPath(new DateTime(2026,11,30)).EndsWith(Path.Combine("2026년","49W (11.30~12.6)"))&&
            weekly.FolderPath(new DateTime(2027,1,1)).EndsWith(Path.Combine("2026년","53W (12.28~1.3)"))&&
            new FolderArchive(Path.Combine(root,"weekly")).FolderPath(new DateTime(2026,11,30)).EndsWith(Path.Combine("11월","11월30일")),"weekly folders share one ISO week and keep the ISO year");
        var day=new DateTime(2026,12,2);
        var weekSource=Path.Combine(root,"주간 자료.txt");
        File.WriteAllText(weekSource,"fixture");
        var added=weekly.ImportAsync(day,new[]{weekSource}).Result;
        Check(added.Added==1&&File.Exists(Path.Combine(weekly.WeekPath(day),"주간 자료.txt"))&&weekly.NamesOn(new DateTime(2026,12,6)).Length==1&&
            !Directory.Exists(weekly.DayPath(day)),"weekly import lands in the week folder for every date of that week");
        var moved=new DesktopSize{Width=1000,Height=600,FreePosition=true,Left=2500,Top=-40};
        var screen=new Rect(1920,0,1920,1040);
        var placed=DesktopLayout.Dashboard(screen,moved);
        moved.Left=300;
        moved.Top=120;
        var inside=DesktopLayout.Dashboard(screen,moved);
        Check(placed.Right==screen.Right&&placed.Top==0&&inside.Left==2220&&inside.Top==120&&DesktopLayout.AnchoredLeft(moved)&&!DesktopLayout.AnchoredBottom(moved),
            "moved calendar keeps its spot on the chosen monitor and never leaves it");
        var lunarPrefs=new DesktopPreferences(Path.Combine(root,"lunar-layout.json"));
        Check(lunarPrefs.Size.ShowLunar && lunarPrefs.Size.WeekView && !lunarPrefs.Size.FolderByWeek && !lunarPrefs.Size.LinkArchive &&
            !lunarPrefs.Size.ReadingMode && lunarPrefs.Size.EventTextSize==12,"new defaults are five weeks and daily archive copies");
        var oldLayout=Path.Combine(root,"existing-layout.json");
        File.WriteAllText(oldLayout,"{\"WeekView\":false,\"FolderByWeek\":true,\"LinkArchive\":true}");
        var preserved=new DesktopPreferences(oldLayout).Size;
        Check(!preserved.WeekView && preserved.FolderByWeek && preserved.LinkArchive,"explicit archive and monthly choices survive upgrade");
        File.WriteAllText(oldLayout,"{\"ShowLunar\":true}");
        preserved=new DesktopPreferences(oldLayout).Size;
        Check(!preserved.WeekView && preserved.FolderByWeek,"older settings retain their previous implicit defaults");
        var workFile=Path.Combine(root,"workday-test.json");
        var tasksForDate=new PlannerStore(workFile);
        tasksForDate.Save(new PlannerTask{Title="회의 자료 검토",DueDay="2026-12-11",DueTime="16:00",Notes="보존"});
        var taskId=tasksForDate.Tasks.Single().Id;
        tasksForDate.AssignWorkday(taskId,new DateTime(2026,12,8));
        var movedTask=new PlannerStore(workFile).Tasks.Single();
        Check(movedTask.Id==taskId && movedTask.CalendarDates().Count()==2 && movedTask.Due.Value.Day==11 && movedTask.DueTime.Value.Hours==16 &&
            movedTask.Planned.Value.Day==8 && movedTask.Description=="보존","assigning work date preserves task identity and deadline");
        tasksForDate.AssignWorkday(taskId,new DateTime(2026,12,11));
        tasksForDate.SetDone(taskId,true);
        Check(tasksForDate.Tasks.Single().CalendarDates().Single().Completed,"same-day work and submission appear once with shared completion");
        var m30=BoltStrength.Evaluate(30,BoltStrength.Grades[0],3,1,.2m);
        Check(m30.StressArea==561&&BoltStrength.Kgf(m30.TensileN)=="28,603 kgf"&&BoltStrength.Kgf(m30.AllowN)=="4,004 kgf"&&m30.Notes.Count>0&&
            BoltStrength.Evaluate(30,BoltStrength.Grades[1],3,1,.2m).Notes.Any(n=>n.Contains("M24"))&&
            BoltStrength.Evaluate(20,BoltStrength.Grades[6],1,1,.2m).YieldN==245*660m&&Reject(()=>BoltStrength.Evaluate(30,BoltStrength.Grades[0],.5m,1,.2m)),"bolt strength by size and grade");
        var remote=new Fake();
        var aiPath=Path.Combine(root,"ai.dat");
        using(var ai=new AiAssistant(aiPath,remote)){
            var opt=ai.Options.Copy();
            opt.ClaudeKey="only-for-fixture";
            ai.Save(opt);
            Check(!File.ReadAllText(aiPath).Contains(opt.ClaudeKey),"AI credential encrypted at rest");
            Check(ai.Query(QueryMode.Claude,"only this question",CancellationToken.None).Result=="Claude response" && remote.Auth && remote.Url=="https://api.anthropic.com/v1/messages" &&
              remote.Body.Contains("only this question")&&!remote.Body.Contains("커넥터"),"Claude request target, authentication, no automatic calendar context");
            Check(ai.Options.ClaudeModel=="claude-opus-5-5" && remote.Body.Contains("\"effort\":\"low\"") && remote.Body.Contains("\"fallbacks\":\"default\""),"current default model with fast effort and refusal fallback");
            remote.Status=HttpStatusCode.Unauthorized;
            Check(Reject(()=>ai.Query(QueryMode.Claude,"test",CancellationToken.None).GetAwaiter().GetResult()),"API account error surfaced");
        }
        using(var ai=new AiAssistant(aiPath))Check(ai.Ready(QueryMode.Claude)&&ai.Options.ClaudeKey=="only-for-fixture","current Windows user can reopen credentials");
    }
    static DragEventArgs Drag(Border cell,IDataObject data,RoutedEvent kind)
    {
        var ctor=typeof(DragEventArgs).GetConstructors(BindingFlags.NonPublic|BindingFlags.Instance).First(c=>c.GetParameters().Length==5);
        var e=(DragEventArgs)ctor.Invoke(new object[]{data,DragDropKeyStates.LeftMouseButton,DragDropEffects.Copy|DragDropEffects.Move,cell,new Point(6,8)});
        e.RoutedEvent=kind;
        cell.RaiseEvent(e);
        return e;
    }
    static void UiCheck(string root,string mode)
    {
        var native=mode=="native";
        RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var now=DateTime.Today;
        var prefs=new DesktopPreferences(Path.Combine(root,"layout.json"));
        var planner=new PlannerStore(Path.Combine(root,"planner.json"));
        var archive=new FolderArchive(Path.Combine(root,"archive"));
        var editor=new PlannerEditor(planner,prefs);
        var fpath=Path.Combine(root,"fx.json");
        LocalFile.Write(fpath,new ExchangeQuote{Provider="Wise",DongPerWon=19.9738m,AsOfUnix=DateTimeOffset.UtcNow.ToUnixTimeSeconds()});
        using(var ai=new AiAssistant(Path.Combine(root,"ai.dat"),new Fake()))
        using(var cloud=new CloudLibrary(app.Dispatcher,root))using(var feed=new ExchangeRateFeed(fpath))
        using(var settings=new AppearanceWindow(prefs,delegate{},ai.OpenSettings,cloud,planner))
        using(var board=new DashboardView(cloud,planner,prefs,editor,archive,feed,delegate{},settings.Open,delegate{},ai:ai))
        {
            var w=new Window{Title="CtrlDesk 장비 달력 검증",Width=1280,Height=760,Background=Ui.Surface};
            HwndSource host=null;
            Ui.UseSoftwareRendering(w);
            if(!native)w.Content=board;
            w.Show();
            if(native){
                var hp=new HwndSourceParameters("검증 바탕화면",1240,690){ParentWindow=new WindowInteropHelper(w).Handle,
                    WindowStyle=0x50000000|NativeMethods.ClipSiblings|NativeMethods.ClipChildren,ExtendedWindowStyle=NativeMethods.NoActivate|NativeMethods.NoParentNotify,
                    UsesPerPixelTransparency=true,TreatAsInputRoot=true};
                host=new HwndSource(hp);
                host.CompositionTarget.RenderMode=RenderMode.SoftwareOnly;
                host.RootVisual=board;
            }
            Idle();
            w.UpdateLayout();
            var cal=Visuals<CalendarView>(board).Single();
            Func<string,TextBox> edit=label=>native?Named<TextBox>(app.Windows.OfType<Window>().Single(q=>q.Title==label),label):Named<TextBox>(board,label);
            var first=Visuals<UniformGrid>(cal).Single(u=>u.Columns==1);
            var isoWeek=System.Globalization.CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(CalendarView.Monday(now).AddDays(3),System.Globalization.CalendarWeekRule.FirstFourDayWeek,DayOfWeek.Monday)+"W";
            Check(first.ActualWidth<=31&&Has(cal,isoWeek),"compact ISO gutter");
            Check(Visuals<Thumb>(cal).Any(t=>t.IsVisible&&AutomationProperties.GetName(t)=="달력 위치 옮기기"),"move handle in the calendar header");
            Check(Named<Button>(board,"베트남 동을 원화로 환산").IsVisible && Named<Button>(board,"원화를 베트남 동으로 환산").IsVisible,"currency choices available on first launch");
            Check(Has(board,"500,000 VND = ₩25,033"),"headline groups numeric VND and rounds the quoted amount with the won sign");
            if(native){Visuals<InlineEntry>(board).Single(e=>AutomationProperties.GetName(e)=="환산할 금액").Begin();Idle();}
            var currency=edit("환산할 금액");
            currency.Text="1000000";
            Check(Has(board,"1,000,000동 ≈ 50,066원"),"currency updates while typing without Enter");
            Click(board,"원화를 베트남 동으로 환산");
            Idle();
            Check(Has(board,"1,000,000원 ≈ 19,973,800동")&&prefs.Size.CurrencyFromWon,"source toggle recomputes and persists");
            Click(board,"베트남 동을 원화로 환산");
            Idle();
            if(native){foreach(var b in Visuals<InlineEntry>(board))b.CloseKeyboard(true);}
            Click(board,"동·원 금액 환산");
            Idle();
            if(native){Visuals<InlineEntry>(board).First(b=>AutomationProperties.GetName(b)=="할 일 바로 입력").Begin();Idle();}
            var todo=edit("할 일 바로 입력");
            Enter(todo,"다음 주 화요일 09:30 고객사 인터페이스 회의");
            Idle();
            Check(Has(board,"다음 주 회의")&&Has(board,"고객사 인터페이스 회의")&&planner.Events.Single().Category==WorkCategory.Meeting,"sidebar Enter files a dated meeting into the pinned agenda");
            if(native){foreach(var b in Visuals<InlineEntry>(board))b.CloseKeyboard(true);}
            planner.AddQuickTask("다음 주 고객사 시운전 회의");
            Idle();
            Check(Has(board,"요일 미정"),"unscheduled meeting visible in next week");
            planner.AddQuickTask("다음 주 수요일 10:00 고객사 검토 회의");
            for(int i=0;i<20;i++)planner.AddQuickTask("설비 점검 "+i);
            Idle();
            var pinned=Visuals<UpcomingAgenda>(board).Single(x=>AutomationProperties.GetName(x)=="다음 주 회의");
            Check(Visuals<Button>(pinned).Count(x=>x.IsVisible)==3 && Has(pinned,"회의 1건 더 보기"),"two meetings and one overflow action above twenty tasks");
            var railTask=planner.Tasks.First(x=>x.Title=="설비 점검 1");
            Click(board,railTask.Title+" 작업일 지정");
            Idle();
            Named<DatePicker>(board,"작업일").SelectedDate=now.AddDays(2);
            Idle();
            Check(planner.Tasks.Single(x=>x.Id==railTask.Id).Planned==now.AddDays(2).Date && pinned.IsVisible,"accessible date assignment returns to the overview");
            var size=prefs.Size.Copy();
            size.WeekView=true;
            size.WeeksBefore=2;
            size.WeeksAfter=3;
            prefs.Apply(size);
            Idle();
            var rangeStart=CalendarView.Monday(DateTime.Today).AddDays(-14);
            var rangeEnd=rangeStart.AddDays(41);
            Check(first.Rows==6&&Has(cal,rangeStart.ToString("M.d"))&&Has(cal,rangeEnd.ToString("M.d")),"asymmetric 2 before and 3 after");
            var anchor=new DateTime(2027,2,6);
            cal.SetDate(anchor,true);
            Idle();
            Check(Has(cal,"KR 설 연휴")&&Has(cal,"VN 뗏")&&Has(cal,"53W")==false,"both countries visible in one cell");
            Check(Has(cal,"(음)1.1")&&Has(cal,"입춘"),"lunar new year and solar term shown in the cells");
            var cell=Visuals<Border>(cal).Single(b=>b.Tag is DateTime&&(DateTime)b.Tag==anchor);
            var daySource=Path.Combine(root,"가상 결선도");
            Directory.CreateDirectory(daySource);
            File.WriteAllText(Path.Combine(daySource,"example.txt"),"fixture");
            var data=new DataObject(DataFormats.FileDrop,new[]{daySource});
            Check(Drag(cell,data,DragDrop.PreviewDragOverEvent).Effects==DragDropEffects.Copy,"file drag copy accepted on calendar");
            Check(Has(cell,"2월 6일 · 사본 보관"),"target immediately explains the drop");
            Wait(1450);
            Check(!Directory.Exists(archive.FolderPath(anchor)),"hover does not copy before release");
            Drag(cell,data,DragDrop.PreviewDropEvent);
            var target=Path.Combine(archive.DayPath(anchor),"가상 결선도","example.txt");
            for(var i=0;i<40&&!File.Exists(target);i++)Wait(60);
            Check(File.Exists(target)&&File.Exists(Path.Combine(daySource,"example.txt")),"drop commits to selected date and preserves source");
            Idle();
            Check(!archive.ByWeek && Visuals<Button>(cal).Any(b=>AutomationProperties.GetName(b)==PlannerStore.DayKey(anchor)+" 이력 1개 열기"),"new installs use daily copies");
            size=prefs.Size.Copy();
            size.FolderByWeek=true;
            size.LinkArchive=true;
            prefs.Apply(size);
            Idle();
            cell=Visuals<Border>(cal).Single(b=>b.Tag is DateTime&&(DateTime)b.Tag==anchor);
            Drag(cell,data,DragDrop.PreviewDragOverEvent);
            Check(Has(cell,"5W · 원본 바로가기"),"a weekly shortcut has the correct destination and action");
            Drag(cell,data,DragDrop.PreviewDropEvent);
            for(var i=0;i<60&&archive.NamesOn(anchor,true).Length==0;i++)Wait(50);
            Check(archive.NamesOn(anchor,true).Single().EndsWith(".lnk") && File.Exists(target),"weekly shortcuts preserve the previous daily archive");
            size=prefs.Size.Copy();
            size.FolderByWeek=false;
            size.LinkArchive=false;
            prefs.Apply(size);
            Idle();
            Check(Visuals<Button>(cal).Any(b=>AutomationProperties.GetName(b)=="5주차 이력 1개 열기"),"historical weekly files remain accessible in daily mode");
            Idle();
            Click(cal,"선택한 날짜에 일정 추가");
            Idle();
            var quick=edit(PlannerStore.DayKey(anchor)+" 일정 입력");
            Enter(quick,"케이블 변경 메모");
            Idle();
            Check(planner.Events.Any(e=>e.Title=="케이블 변경 메모"&&e.Category==WorkCategory.Note),"date keyboard input saves inline memo");
            var noteButton=Visuals<Button>(cal).Single(b=>AutomationProperties.GetName(b).Contains("케이블 변경 메모"));
            noteButton.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Control.MouseDoubleClickEvent});
            Idle();
            quick=edit(PlannerStore.DayKey(anchor)+" 일정 입력");
            Enter(quick,"변경 메모 수정");
            Idle();
            Check(planner.Events.Any(e=>e.Title=="변경 메모 수정")&&!planner.Events.Any(e=>e.Title=="케이블 변경 메모"),"double-click edits the existing memo in place");
            Click(cal,"선택한 날짜에 일정 추가");
            Idle();
            Enter(edit(PlannerStore.DayKey(anchor)+" 일정 입력"),"09:30 설비 회의");
            Idle();
            Check(new PlannerStore(Path.Combine(root,"planner.json")).Events.Any(e=>e.Title=="설비 회의"&&e.Start==anchor.AddHours(9.5))&&Has(cal,"설비 회의"),"09:30 meeting saves on its date and remains visible after reload");
            if(!native){
                foreach(var modeName in new[]{"주","일","목록"}){var chosen=prefs.Size.Copy();chosen.DetailView=modeName;prefs.Apply(chosen);Idle();
                    Check(Has(cal,"설비 회의"),"meeting visible in "+modeName+" view");}
                Click(cal,"선택한 날짜에 일정 추가");
                Idle();
                Enter(edit(PlannerStore.DayKey(anchor)+" 일정 입력"),"10:15 결선도 회의");
                Idle();
                Check(prefs.Size.DetailView=="일"&&planner.Events.Any(e=>e.Title=="결선도 회의"),"quick add works from alternate views");
                var back=prefs.Size.Copy();
                back.DetailView=null;
                prefs.Apply(back);
                Idle();
                Click(cal,"회의록");
                Idle();
                var project=app.Windows.OfType<ProjectDesk>().Single();
                Check(Has(project,"회의록")&&!Has(cal,"현장 인원"),"minutes opens from the simplified desktop header");
                Click(project,"자료 이력");
                Idle();
                Check(Has(project,"날짜별 자료 이력"),"selected date opens material archive");
                Check(!Has(project,"마감 역산"),"workspace has no deadline backplanning tab");
                project.Close();
                settings.Open();
                Idle();
                Check(Has(settings,"표시할 기간")&&Has(settings,"공휴일"),"new grouped calendar settings");
                Click(settings,"서비스 연결");
                Idle();
                Check(Has(settings,"ICS 파일 선택")&&Has(settings,"구독 저장"),"calendar import and read-only subscriptions are reachable");
                Click(settings,"화면 배치");
                Idle();
                Check(Has(settings,"이동 손잡이"),"layout page explains the move handle");
                var free=prefs.Size.Copy();
                free.FreePosition=true;
                prefs.Apply(free);
                Idle();
                Click(settings,"↖  왼쪽 위");
                Idle();
                Check(!prefs.Size.FreePosition&&prefs.Size.Position==DashboardPosition.TopLeft,"a corner button snaps a moved calendar back");
                var box=Named<TextBox>(settings,"할 일 너비");
                Enter(box,"225");
                Idle();
                Check(prefs.Size.TasksWidth==225,"direct numeric settings entry");
                Click(settings,"달력 보기");
                Idle();
                Click(settings,"한국 공휴일 표시");
                Idle();
                Check(!Has(cal,"KR 설 연휴")&&Has(cal,"VN 뗏"),"independent holiday toggles");
                Click(settings,"프로그램");
                Idle();
                Check(Visuals<Button>(settings).Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="Windows 시작 시 자동 실행")&&Has(settings,"CtrlDesk "+Installation.Version),"program settings with start-up toggle and version");
                Click(settings,"달력 보기");
                Idle();
                Click(settings,"완료");
                var calc=new CalculatorWindow();
                calc.Show();
                Idle();
                var calcTabs=(TabControl)calc.Content;
                Check(((TabItem)calcTabs.SelectedItem).Header.ToString()=="용량 검토" && Named<TextBlock>(calc,"용량 검토 메인 차단기").Text.EndsWith("AT"),"calculator opens on the capacity review with the example list");
                Named<TextBox>(calc,"현지 메인 차단기 AT").Text="10";
                Idle();
                Check(Visuals<Border>(calc).Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="검토 메인 차단기 다름"),"undersized local breaker flagged in review mode");
                calcTabs.SelectedItem=calcTabs.Items.Cast<TabItem>().First(t=>Equals(t.Header,"볼트 강도"));
                Idle();
                Check(Named<TextBlock>(calc,"볼트 허용 인장 하중").Text=="4,004 kgf"&&Named<TextBlock>(calc,"볼트 파단 하중").Text=="28,603 kgf","bolt tab opens on M30 SUS A2-50");
                var tabs=Visuals<TabControl>(calc).Single();
                Check(tabs.Items.Count==8 && tabs.Items.Cast<TabItem>().Any(t=>Equals(t.Header,"일반 계산")),"eight usable calculation modes including arithmetic");
                calc.Close();
                ai.Select(QueryMode.Claude);
                Idle();
                Enter(Named<TextBox>(board,"Claude 질문"),"테스트 질문");
                Idle();
                var answer=app.Windows.OfType<AiAnswerWindow>().Single();
                Check(Has(answer,"Claude 연결 필요"),"unconfigured AI keeps question locally for setup");
                answer.Close();
                var config=ai.Options.Copy();
                config.ClaudeKey="test-only";
                ai.Save(config);
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                Enter(Named<TextBox>(board,"Claude 질문"),"새 질문");
                Idle();
                answer=app.Windows.OfType<AiAnswerWindow>().Single();
                Check(Named<TextBox>(answer,"전송 미리보기").Text.Contains("새 질문")&&!Visuals<TextBox>(answer).Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="AI 답변"),"remote send waits for the preview");
                Click(answer,"미리보기 확인 후 보내기");
                for(int i=0;i<40 && !Visuals<TextBox>(answer).Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="AI 답변");i++)Wait(30);
                Check(Named<TextBox>(answer,"AI 답변").Text=="Claude response","confirmed question renders a provider response in the assistant");
                Check(!ai.Options.SendWithoutPreview&&Visuals<Button>(answer).Any(b=>b.IsVisible&&Equals(b.Content,"보낸 내용 보기")),"preview stays enabled until explicitly changed and submitted contents remain visible");
                answer.Close();
                ai.Select(QueryMode.Google);
                Idle();
                Check(Named<TextBox>(board,"Google 검색").IsVisible&&DesktopLink.GoogleQuery("PLC A&B").Query.Contains("%26"),"Google mode restored and query stays URL encoded");
            }
            if(host!=null){host.RootVisual=null;host.Dispose();}w.Close();
            app.Shutdown();
        }
    }
}
