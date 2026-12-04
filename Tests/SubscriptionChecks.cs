using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using CtrlDesk;

internal static class SubscriptionChecks
{
    private const string FamilyTitle = "가상 면담 Q7", FamilyPlace = "가상 상담실 B", OriginalId = "private-id-fixture";
    private const string WorkTitle = "가상 도면 R03 회의", WorkPlace = "가상 회의실 A";
    private const string Address = "https://fixture.invalid/ics?token=NEVER-SEND";
    private const string SecretTitle = "가상 개인 메모 Z6";
    private static readonly DateTime Day = DateTime.Today;

    private static void Check(bool yes, string label)
    { if (!yes) throw new InvalidOperationException(label); Console.WriteLine("PASS " + label); }

    private sealed class Mock : HttpMessageHandler
    {
        internal Func<HttpRequestMessage,string,string> Reply;
        internal readonly List<string> Bodies = new List<string>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync();
            Bodies.Add(body);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Reply(request, body), Encoding.UTF8, "application/json") };
        }
    }

    private static string Ics(string title, string uid, int hour, string classification, string transparency)
    {
        string date = Day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return String.Join("\r\n", new[]{"BEGIN:VEVENT","UID:"+uid,"DTSTAMP:"+date+"T000000Z",
            "DTSTART:"+date+"T"+hour.ToString("00")+"0000","DTEND:"+date+"T"+(hour+1).ToString("00")+"0000",
            "CLASS:"+classification,"TRANSP:"+transparency,"SUMMARY:"+title,"LOCATION:"+FamilyPlace,
            "DESCRIPTION:가상 가족 문서 P44","END:VEVENT",""});
    }

    private static void SeedExistingSubscription(string root)
    {
        string raw = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//CtrlDesk QA//KO\r\nX-WR-CALNAME:가상 가족 달력\r\n" +
            Ics(FamilyTitle,OriginalId,16,"PRIVATE","OPAQUE") + Ics("가상 음악 수업","music",18,"PUBLIC","OPAQUE") +
            Ics("가상 참고 공지","notice",12,"PUBLIC","TRANSPARENT") + "END:VCALENDAR\r\n";
        var old = new CalendarFeedCache { Url=Address, Text=raw, CheckedUtc=DateTime.UtcNow.ToString("o") };
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(CloudJson.Write(old)),null,DataProtectionScope.CurrentUser);
        File.WriteAllText(Path.Combine(root,"ics-feed.dat"),CloudJson.Write(Convert.ToBase64String(bytes)));
    }

    private static void SeedGoogle(CloudLibrary cloud, string alias = "가상 설계팀")
    {
        bool visibility = false;
        using (var client = new HttpClient(new Mock { Reply = (req,body) => {
            if (req.RequestUri.AbsolutePath.EndsWith("calendarList",StringComparison.Ordinal))
                return CloudJson.Write(new {items=new[] {
                    new { id="qa-work@example.invalid", summary=alias, primary=true, selected=true },
                    new { id="qa-empty@example.invalid", summary="가상 빈 달력", primary=false, selected=true }}});
            if (req.RequestUri.AbsolutePath.Contains("qa-empty")) return "{\"items\":[]}";
            visibility = Uri.UnescapeDataString(req.RequestUri.Query).Contains("visibility");
            var start=new {dateTime=new DateTimeOffset(Day.AddHours(9)).ToString("o")};
            var end=new {dateTime=new DateTimeOffset(Day.AddHours(10)).ToString("o")};
            return CloudJson.Write(new {items=new[] {
                new { id="work-55",summary=WorkTitle,location=WorkPlace,description="가상 도면 본문 W123",visibility="default",start,end },
                new { id="secret-56",summary=SecretTitle,location="가상 비공개 위치",description="가상 본문",visibility="private",start,end }}});
        }}))
        {
            var api = new CloudApi(client);
            var items = api.ReadGoogle("fixture",Day,Day.AddDays(1),CancellationToken.None).GetAwaiter().GetResult();
            Check(visibility && items.Single(e=>e.Title==SecretTitle).SourcePrivate,"Google fetch reads event-level privacy from the provider");
            cloud.SetGoogleEntries(items,api.Sources);
        }
    }

    private static string Week(CloudLibrary cloud, PlannerStore planner)
    { return AssistantContext.Build(planner,Day,AssistantScope.ThisWeek,cloud.Events); }

    private static CalendarEntry Entry(CloudLibrary cloud,string title)
    { return cloud.Events.Single(e=>e.Title==title); }

    private static void PrivacyText(string text)
    {
        foreach (var value in new[]{FamilyTitle,FamilyPlace,SecretTitle,"가상 음악 수업","가상 참고 공지","가상 가족 문서 P44","가상 도면 본문 W123",OriginalId,"qa-work@example.invalid","NEVER-SEND","가상 가족 달력"})
            if (text.Contains(value)) throw new Exception("Unexpected private fixture field in outbound data: "+value);
    }

    private static void Models(string root, CloudLibrary cloud, PlannerStore planner)
    {
        var family=Entry(cloud,FamilyTitle);
        var work=Entry(cloud,WorkTitle);
        Check(cloud.Sources.Length==3&&cloud.Sources.Any(c=>c.Name=="가상 빈 달력")&&family.SourcePrivate,"empty Google calendars and a cached ICS subscription are selectable");
        string initial=Week(cloud,planner);
        Check(initial.Contains("로컬 설계 검토")&&!initial.Contains(WorkTitle)&&!initial.Contains(FamilyTitle)&&!initial.Contains(FamilyPlace),
            "existing subscriptions upgrade to no AI attachments");
        Check(CalendarVisibility.ForView(work,CalendarAudience.Work).IsBusyPlaceholder &&
            CalendarVisibility.ForView(family,CalendarAudience.All).Title==FamilyTitle,"unclassified subscriptions keep full details in All and only occupied time in Work");
        var due=Reminders.Due(new[]{family},family.Start.AddMinutes(-3),5,new HashSet<string>(),CalendarAudience.All);
        Check(due.Length==1&&due[0].IsBusyPlaceholder&&due[0].Location==null,"unclassified downloaded reminders do not show private details");
        var slot=family.Copy();
        slot.Start=new DateTime(2026,12,7,9,0,0);
        slot.End=slot.Start.AddHours(1);
        Check(FreeTime.Find(new[]{slot},slot.Start,TimeSpan.FromHours(1),slot.End.AddHours(1))==slot.End,"a private event continues to occupy the same time");
        var fullDay=family.Copy();
        fullDay.Start=slot.Start.Date;
        fullDay.End=fullDay.Start.AddDays(1);
        fullDay.AllDay=true;
        Check(FreeTime.Find(new[]{fullDay},slot.Start,TimeSpan.FromHours(1),slot.End.AddHours(1))==null,"an opaque all-day subscription blocks a work slot");
        fullDay.ShowAsFree=true;
        Check(FreeTime.Find(new[]{fullDay},slot.Start,TimeSpan.FromHours(1),slot.End.AddHours(1))==slot.Start,"a transparent all-day subscription leaves the slot open");
        var note=planner.Meeting(family);
        planner.SaveMinutes(family,note,"가상 과거 노트","","");
        Check(!planner.WorkMeetingsFor(cloud.Events).Any(m=>m.EventId==family.Id)&&!planner.WorkMeetingsFor(null).Any(m=>m.EventId==family.Id),
            "legacy external meeting notes stay out of work lists while private or disconnected");
        cloud.SetSubscription(family.SubscriptionKey,SubscriptionView.Life,CalendarAttachment.Details);
        Check(cloud.Policy.Get(family.SubscriptionKey).AI==CalendarAttachment.None,"life calendars cannot grant AI event details");
        cloud.SetSubscription(family.SubscriptionKey,SubscriptionView.Life,CalendarAttachment.Busy);
        var safe=SubscriptionPolicy.ForAI(Entry(cloud,FamilyTitle));
        Check(safe.Title=="바쁨"&&safe.Id==null&&safe.SubscriptionKey==null&&safe.Calendar==null&&safe.Description==null&&safe.Location==null&&safe.Start==family.Start&&safe.End==family.End,
            "busy projection is a new time-only record with no event identity or source");
        Check(SubscriptionPolicy.ForAI(Entry(cloud,"가상 참고 공지"))==null,"transparent events contribute no busy interval");
        cloud.SetSubscription(work.SubscriptionKey,SubscriptionView.Work,CalendarAttachment.Details);
        Check(CalendarVisibility.Details(CalendarAudience.Work,Entry(cloud,WorkTitle))&&!CalendarVisibility.Details(CalendarAudience.Work,Entry(cloud,SecretTitle))&&
            CalendarVisibility.Details(CalendarAudience.Life,Entry(cloud,FamilyTitle)), "work, life and private overrides agree across views");
        string shared=Week(cloud,planner);
        PrivacyText(shared);
        Check(shared.Contains(WorkTitle)&&shared.Contains(WorkPlace)&&shared.Contains("16:00~17:00 바쁨"),"weekly AI material contains permitted work details and an anonymous busy period");
        cloud.SetEventExclusion(Entry(cloud,WorkTitle),true);
        Check(!Week(cloud,planner).Contains(WorkTitle)&&CalendarVisibility.Details(CalendarAudience.Work,Entry(cloud,WorkTitle)),
            "excluding one occurrence from AI leaves the appointment visible in Work");
        var restored=new SubscriptionPolicy(Path.Combine(root,"calendar-sharing.json"));
        Check(restored.Apply(work).ExcludeFromAI&&restored.Get(family.SubscriptionKey).AI==CalendarAttachment.Busy,"saved choices and individual exceptions survive restart");
        string saved=File.ReadAllText(Path.Combine(root,"calendar-sharing.json"));
        Check(!saved.Contains("fixture.invalid")&&!saved.Contains("qa-work@")&&!saved.Contains(WorkTitle),"persistence contains opaque identifiers only");
        cloud.SetEventExclusion(Entry(cloud,WorkTitle),false);
        SeedGoogle(cloud,"가상 설계팀");
        Check(Week(cloud,planner).Contains(WorkTitle),"re-fetch applies preferences by calendar ID");
        var legacyPath=Path.Combine(root,"old-file-import.json");
        var legacy=new PlannerStore(legacyPath);
        var old=family.Copy();
        old.SourcePrivate=false;
        legacy.ImportCalendar(new[]{old});
        Check(legacy.ImportCalendar(new[]{family})==0 && new PlannerStore(legacyPath).Events.Single().SourcePrivate &&
            !AssistantContext.Build(legacy,Day,AssistantScope.ThisWeek).Contains(FamilyTitle),
            "reimporting a formerly unmarked local ICS record upgrades its privacy without duplicating it");
        var all=cloud.Sources.Single(c=>c.Name=="가상 빈 달력");
        cloud.SetSubscription(all.Key,SubscriptionView.Work,CalendarAttachment.None);
    }

    private static void Settings(string root, CloudLibrary cloud, PlannerStore planner, DesktopPreferences prefs)
    {
        using(var settings=new AppearanceWindow(prefs,delegate{},delegate{},cloud,planner))
        {
            WindowProbe.Isolate(settings);
            settings.Open();
            WindowProbe.Click(settings,"서비스 연결");
            var scope=WindowProbe.Named<ComboBox>(settings,"가상 가족 달력 달력 표시");
            var echo=WindowProbe.Named<ComboBox>(settings,"가상 가족 달력 AI 첨부");
            var pick=WindowProbe.Named<ComboBox>(settings,"가상 설계팀 AI 첨부");
            Check(scope.SelectedIndex==2&&echo.SelectedIndex==1&&echo.Items.Count==2&&pick.Items.Count==3,"native settings reflect source-specific choices");
            scope.SelectedIndex=1;
            echo.SelectedIndex=2;
            scope.SelectedIndex=2;
            WindowProbe.Idle();
            Check(echo.SelectedIndex==0&&!echo.Items.Contains("제목·장소")&&!Week(cloud,planner).Contains(FamilyTitle),"moving a work calendar to Life clears its detail grant");
            echo.SelectedIndex=1;
            WindowProbe.Idle();
            settings.Width=690;
            settings.Height=665;
            scope.BringIntoView();
            WindowProbe.Idle();
            WindowProbe.Snap(settings,root,"구독 달력 공유 범위");
            settings.Width=455;
            settings.Height=510;
            echo.BringIntoView();
            WindowProbe.Idle();
            Check(echo.Focusable&&echo.IsTabStop&&WindowProbe.InClientArea(settings,echo),"sharing controls wrap and remain keyboard reachable at 455 pixels");
            string policyPath=Path.Combine(root,"calendar-sharing.json");
            int before=cloud.DisclosureVersion;
            using(var lockFile=new FileStream(policyPath,FileMode.Open,FileAccess.Read,FileShare.None))
            { echo.SelectedIndex=0;WindowProbe.Idle(); }
            Check(echo.SelectedIndex==1&&cloud.DisclosureVersion==before&&WindowProbe.All<TextBlock>(settings).Any(t=>t.Text.Contains("저장하지 못했습니다")),
                "a failed preference write restores the previous selection and sharing scope");
            settings.Close();
        }
    }

    private static void WaitFor(Func<bool> ready)
    {
        var end=DateTime.UtcNow.AddSeconds(5);
        while(!ready()){if(DateTime.UtcNow>end)throw new TimeoutException("Windows UI did not update");WindowProbe.Idle();Thread.Sleep(8);}
    }

    private static void Views(string root,Application app,CloudLibrary cloud,PlannerStore planner,DesktopPreferences prefs)
    {
        var editor=new PlannerEditor(planner,prefs);
        var workKey=Entry(cloud,WorkTitle).SubscriptionKey;
        var options=prefs.Size.Copy();
        options.Audience=CalendarAudience.Work;
        options.WeekView=false;
        options.DetailView=null;
        prefs.Apply(options);
        using(var search=new SearchWindow(cloud,planner,editor,prefs))
        {
            WindowProbe.Isolate(search);
            search.LocationChanged+=delegate{if(search.Left!=-4800)search.Left=-4800;};
            search.Open("가상");
            var list=WindowProbe.All<ListBox>(search).Single();
            WaitFor(()=>list.Items.OfType<ListBoxItem>().Select(i=>(UnifiedHit)i.Tag).Any(h=>h.Name==WorkTitle));
            Check(!list.Items.OfType<ListBoxItem>().Select(i=>(UnifiedHit)i.Tag).Any(h=>h.Name==FamilyTitle||h.Name==SecretTitle),"the actual Work search returns the opted-in meeting and hides ambiguous family/private titles");
            cloud.SetSubscription(workKey,SubscriptionView.Life,CalendarAttachment.None);
            Check(!list.Items.OfType<ListBoxItem>().Select(i=>(UnifiedHit)i.Tag).Any(h=>h.Name==WorkTitle),"search clears stale privileged rows as soon as the source is reclassified");
            search.Close();
        }
        cloud.SetSubscription(workKey,SubscriptionView.Work,CalendarAttachment.Details);
        var files=new FolderArchive(Path.Combine(root,"files"));
        using(var fx=new ExchangeRateFeed(Path.Combine(root,"fx.json"),new Mock{Reply=(r,b)=>"{}"}))
        using(var board=new DashboardView(cloud,planner,prefs,editor,files,fx,delegate{},delegate{},delegate{}))
        {
            var win=new Window{Content=board,Width=1210,Height=725,Background=Ui.Surface};
            WindowProbe.Isolate(win);
            win.Show();
            WindowProbe.Idle();
            var grid=WindowProbe.All<CalendarView>(board).Single();
            grid.SetDate(Day,true);
            WindowProbe.Idle();
            var cells=grid.EntriesOn(Day);
            Check(cells.Any(e=>e.Title==WorkTitle)&&cells.Any(e=>e.IsBusyPlaceholder&&e.Start.Hour==16)&&
                !cells.Any(e=>e.Title==FamilyTitle||e.Title==SecretTitle),"the desktop dates show a work title and anonymous busy blocks");
            var dayCell=WindowProbe.All<Border>(grid).Single(b=>Equals(b.Tag,Day));
            var tile=WindowProbe.All<Button>(dayCell).First(b=>b.IsVisible&&(AutomationProperties.GetName(b)??"").Contains(WorkTitle));
            var skip=tile.ContextMenu.Items.OfType<MenuItem>().Single(m=>Equals(m.Header,"이 일정은 AI 첨부에서 제외"));
            skip.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WindowProbe.Idle();
            Check(Entry(cloud,WorkTitle).ExcludeFromAI&&!Week(cloud,planner).Contains(WorkTitle)&&grid.EntriesOn(Day).Any(e=>e.Title==WorkTitle),
                "calendar context menu excludes one event from outbound data without changing its date tile");
            cloud.SetEventExclusion(Entry(cloud,WorkTitle),false);
            win.Close();
        }
        var desk=new ProjectDesk(planner,cloud,files,null,d=>{});
        WindowProbe.Isolate(desk);
        var work=Entry(cloud,WorkTitle);
        desk.Open("회의록",Day,work.Id);
        WindowProbe.Idle();
        Check(WindowProbe.Named<TextBox>(desk,"안건")!=null,"an explicitly work-classified external meeting still opens one-click minutes");
        cloud.SetSubscription(workKey,SubscriptionView.Life,CalendarAttachment.None);
        WindowProbe.Idle();
        Check(!WindowProbe.All<TextBox>(desk).Any(b=>b.IsVisible&&AutomationProperties.GetName(b)=="안건")&&
            !WindowProbe.All<TextBlock>(desk).Any(t=>t.IsVisible&&t.Text==WorkTitle),"reclassifying a calendar closes its open work meeting and masks the record");
        desk.Close();
        cloud.SetSubscription(workKey,SubscriptionView.Work,CalendarAttachment.Details);
    }

    private static void RecurringPrivacy()
    {
        var date=Day.ToString("yyyyMMdd",CultureInfo.InvariantCulture);
        var next=Day.AddDays(1).ToString("yyyyMMdd",CultureInfo.InvariantCulture);
        var master=Ics("가상 시리즈","series",10,"CONFIDENTIAL","OPAQUE").Replace("END:VEVENT","RRULE:FREQ=DAILY;COUNT=2\r\nEND:VEVENT");
        var exception=String.Join("\r\n",new[]{"BEGIN:VEVENT","UID:series","DTSTAMP:"+date+"T000000Z","RECURRENCE-ID:"+next+"T100000",
            "DTSTART:"+next+"T110000","DTEND:"+next+"T120000","SUMMARY:가상 개별 회차","END:VEVENT",""});
        var entries=ICalendarReader.Read("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Test//KO\r\n"+master+exception+"END:VCALENDAR\r\n",Address,Day);
        Check(entries.Any(e=>e.Title=="가상 개별 회차")&&entries.All(e=>e.SourcePrivate),"an ICS recurrence override inherits the private series classification");
    }

    private static void WaitForReply(Window chat)
    {
        var until=DateTime.UtcNow.AddSeconds(5);
        while(WindowProbe.All<StackPanel>(chat).Any(p=>p.IsVisible && AutomationProperties.GetName(p)=="답변 기다리는 중"))
        {
            if(DateTime.UtcNow>until)throw new TimeoutException("Mock AI response did not finish");
            WindowProbe.Idle();
            Thread.Sleep(5);
        }
    }

    private static string Reply(QueryMode mode)
    {
        if(mode==QueryMode.GPT)return "{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"가상 응답\"}]}]}";
        if(mode==QueryMode.Claude)return "{\"content\":[{\"type\":\"text\",\"text\":\"가상 응답\"}]}";
        return "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"가상 응답\"}]},\"finishReason\":\"STOP\"}]}";
    }

    private static void Transport(string root, CloudLibrary cloud,PlannerStore planner,QueryMode mode)
    {
        var server=new Mock{Reply=(r,b)=>Reply(mode)};
        var key=Entry(cloud,WorkTitle).SubscriptionKey;
        cloud.SetSubscription(key,SubscriptionView.Work,CalendarAttachment.Details);
        using(var ai=new AiAssistant(Path.Combine(root,"ai-"+mode+".dat"),server))
        {
            var options=ai.Options.Copy();
            options.OpenAIKey=options.ClaudeKey=options.GeminiKey="fixture-only";
            ai.Save(options);
            ai.Planner=planner;
            ai.Calendars=cloud;
            var chat=new AiAnswerWindow(ai,mode);
            WindowProbe.Isolate(chat);
            chat.Show();
            WindowProbe.Idle();
            var week=WindowProbe.Named<CheckBox>(chat,"이번 주 일정 포함");
            week.IsChecked=true;
            chat.Submit(mode,"이번 주 일정 정리");
            var preview=WindowProbe.Named<TextBox>(chat,"전송 미리보기");
            PrivacyText(preview.Text);
            Check(server.Bodies.Count==0&&preview.Text.Contains(WorkTitle)&&preview.Text.Contains("16:00~17:00 바쁨"),mode+" previews the filtered calendar before any request");
            if(mode==QueryMode.GPT)WindowProbe.Snap(chat,root,"AI가 받을 구독 일정");
            cloud.SetEventExclusion(Entry(cloud,WorkTitle),true);
            WindowProbe.Idle();
            Check(!preview.IsVisible&&server.Bodies.Count==0,mode+" revoking detail closes the prepared preview without sending");
            cloud.SetEventExclusion(Entry(cloud,WorkTitle),false);
            chat.Submit(mode,"이번 주 일정 정리");
            WindowProbe.Click(chat,"미리보기 확인 후 보내기");
            WaitForReply(chat);
            Check(server.Bodies.Count==1&&server.Bodies[0].Contains(WorkTitle)&&server.Bodies[0].Contains(WorkPlace),mode+" submits the selected work detail to its mock transport");
            PrivacyText(server.Bodies[0]);
            cloud.SetSubscription(key,SubscriptionView.Work,CalendarAttachment.None);
            chat.Submit(mode,"이어서 다시 정리");
            var updated=WindowProbe.Named<TextBox>(chat,"전송 미리보기");
            PrivacyText(updated.Text);
            Check(!updated.Text.Contains(WorkTitle)&&!updated.Text.Contains(WorkPlace)&&updated.Text.Contains("바쁨"),mode+" follow-up preview drops revoked calendar history");
            WindowProbe.Click(chat,"미리보기 확인 후 보내기");
            WaitForReply(chat);
            Check(server.Bodies.Count==2&&!server.Bodies[1].Contains(WorkTitle)&&!server.Bodies[1].Contains(WorkPlace)&&server.Bodies[1].Contains("바쁨"),
                mode+" follow-up wire body obeys current policy including prior conversation");
            PrivacyText(server.Bodies[1]);
            if(mode==QueryMode.GPT)
            {
                var desk=new ProjectDesk(planner,cloud,new FolderArchive(Path.Combine(root,"reference-files")),ai,d=>{});
                WindowProbe.Isolate(desk);
                desk.Open("회의·회신",Day,Entry(cloud,WorkTitle).Id);
                WindowProbe.Click(desk,"AI에 회신 초안 작성");
                Check(WindowProbe.All<TextBlock>(desk).Any(t=>t.Text.Contains("제목·장소는 AI 첨부에서 제외"))&&server.Bodies.Count==2,
                    "advanced reply draft follows the same source permission");
                    desk.Close();
                WindowProbe.Click(chat,"새 대화");
                week.IsChecked=false;
                options=ai.Options.Copy();
                options.SetSkipPreview(mode,true);
                ai.Save(options);
                cloud.SetSubscription(key,SubscriptionView.Work,CalendarAttachment.Details);
                chat.Prepare("선택한 회의 질문",Entry(cloud,WorkTitle).Id);
                chat.Submit(mode,"선택한 회의 질문");
                var one=WindowProbe.Named<TextBox>(chat,"전송 미리보기");
                PrivacyText(one.Text);
                Check(one.Text.Contains(WorkTitle)&&one.Text.Contains(WorkPlace)&&!one.Text.Contains("16:00")&&server.Bodies.Count==2,
                    "deliberately attached single meeting previews permitted metadata only, even with quick send enabled");
                cloud.SetSubscription(key,SubscriptionView.Work,CalendarAttachment.Busy);
                Check(!one.IsVisible,"revocation also closes an individual meeting attachment preview");
                chat.Submit(mode,"선택한 회의 질문");
                WaitForReply(chat);
                Check(server.Bodies.Count==3&&!server.Bodies[2].Contains(WorkTitle)&&!server.Bodies[2].Contains(WorkPlace),
                    "revoked individual meeting details cannot linger in the draft or request history");
            }
            chat.Close();
        }
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var root=Directory.CreateDirectory(Path.Combine(args[0],"subscriptions")).FullName;
            var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            var planner=new PlannerStore(Path.Combine(root,"planner.json"));
            planner.AddQuickAppointment(Day,"09:30 로컬 설계 검토");
            var prefs=new DesktopPreferences(Path.Combine(root,"desktop.json"));
            using(var empty=new CloudLibrary(app.Dispatcher,Path.Combine(root,"empty")))
                Check(WindowProbe.All<TextBlock>(new SubscriptionPanel(empty)).Any(t=>t.Text.Contains("구독하면 여기에 표시")), "empty state explains how a subscription appears");
            SeedExistingSubscription(root);
            using(var cloud=new CloudLibrary(app.Dispatcher,root))
            {
                SeedGoogle(cloud);
                Models(root,cloud,planner);
                Settings(root,cloud,planner,prefs);
                Views(root,app,cloud,planner,prefs);
                RecurringPrivacy();
                foreach(var mode in new[]{ QueryMode.GPT,QueryMode.Claude,QueryMode.Gemini })Transport(root,cloud,planner,mode);
            }
            app.Shutdown();
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);
        return 1;}
    }
}
