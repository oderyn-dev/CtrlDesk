using System;
using System.Collections.Generic;
using System.Diagnostics;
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
using System.Xml;
using CtrlDesk;

internal static class CalendarMinutesChecks
{
    private static void Check(bool result, string text)
    { if (!result) throw new Exception(text); Console.WriteLine("PASS " + text); }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); }
    }

    private static readonly DateTime April = new DateTime(2026, 4, 6), Feb = new DateTime(2028, 2, 7);
    private static readonly string Title = "가상 도면 회의";
    private static readonly string Agenda = "광센서와 단자대 X1의 결선 표기 확인\n현지 표기 확인 (Cảm biến quang)";
    private static readonly string Decision = "단자대 명칭을 X1으로 통일하고 R03에 반영";
    private static readonly string ActionText = "목요일까지 수정본 전달";
    private static PlannerStore Demo(string path)
    {
        var store = new PlannerStore(path);
        store.Save(new PlannerAppointment { Id = "weekly", Title = Title, Day = "2025-01-06", Repeat = RecurringPlan.Weekly,
            StartsAt = "09:30", EndsAt = "10:00", Place = "가상 회의실", Category = WorkCategory.Meeting });
        store.Save(new PlannerAppointment { Id = "month", Title = "가상 월말 보고", Day = "2025-01-31", Repeat = RecurringPlan.MonthEnd });
        return store;
    }

    private static CalendarEntry[] Search(PlannerStore store, string query)
    {
        var events = UnifiedSearch.LocalEvents(store, query, April, April.AddDays(30));
        return UnifiedSearch.Find(events, store.Tasks, SearchSource.Calendar, query, CancellationToken.None).Hits.Select(h => h.Event).ToArray();
    }

    private static void Periods(string root)
    {
        var path = Path.Combine(root, "periods.json");
        var db = Demo(path);
        foreach (var d in new[] { April, new DateTime(2026,4,30), Feb, new DateTime(2028,2,29) })
            Check(db.EventsBetween(d, d).Length == 1, "distant weekly/month-end occurrence on " + PlannerStore.DayKey(d));
        db.SetColor("weekly", "purple");
        var date = db.EventsBetween(Feb, Feb).Single();
        Check(date.Id == "weekly@20280207" && date.Color == "purple", "stable real occurrence ID and series color");
        Check(Search(db, "2028년 2월 도면").Length == 4 && Search(db,"2028-02-07 도면").Single().Id == date.Id &&
            Search(db, "2028년 2월 29일 보고").Single().Start.Day == 29, "explicit Korean or ISO month/day searches resolve outside today's horizon");
        Check(Search(db, "도면").First().Start.Date == April, "unqualified search prioritizes the period being viewed");
        db.Save(new PlannerAppointment { Id = "old", Title = "옛 FAT 회의", Day = "2000-01-03", Repeat=RecurringPlan.Weekly,
            RepeatUntil="2000-01-31", ExcludedDays=new[]{"2000-01-03"} });
        Check(Search(db,"옛 FAT").Single().Start == new DateTime(2000,1,10), "title search finds an old ended series, skipping its canceled first date");
        db.Save(new PlannerAppointment { Id = "overnight", Title = "가상 시운전", Day="2025-01-05", Repeat=RecurringPlan.Weekly, StartsAt="23:00", EndsAt="01:00" });
        db.Save(new PlannerAppointment { Id = "midnight", Title = "자정 종료", Day="2025-01-05", Repeat=RecurringPlan.Weekly, StartsAt="23:00", EndsAt="00:00" });
        var overlap=db.EventsBetween(Feb,Feb);
        Check(overlap.Any(e=>e.Id=="overnight@20280206" && e.End==Feb.AddHours(1)) && !overlap.Any(e=>e.Id.StartsWith("midnight@")),
            "carry-in crosses midnight; an exact midnight ending stays on the previous day");
        Check(db.EventsBetween(new DateTime(2027,12,27),new DateTime(2028,1,3)).Count(e=>e.Id.StartsWith("weekly@"))==2 &&
            db.EventsBetween(Feb,April).Length==0, "cross-year inclusive boundaries and empty/reversed ranges");
        var edit=db.Appointment(date.Id).Copy();
        edit.Day=PlannerStore.DayKey(Feb.AddDays(1));
        edit.Title="이동한 가상 회의";
        db.EditOccurrence(date.Id,Feb,edit,RepeatScope.One);
        Check(!Search(db,"2028-02-07 도면").Any() && Search(db,"2028-02-08 이동한").Length==1, "one moved occurrence disappears at its former date and appears only once at its destination");
        var next=Feb.AddDays(7);
        var following=db.Appointment("weekly").Copy();
        following.Day=PlannerStore.DayKey(next);
        following.Title="신규 도면 회의";
        db.EditOccurrence("weekly",next,following,RepeatScope.Following);
        Check(Search(db,"2028-02 신규").Length==3 && Search(db,"2027-12 도면").Length==4 && Search(db,"2028-02-08 이동한").Length==1,
            "following edits keep past meetings and detached exceptions");
        var remove=Search(db,"2028-02-21 신규").Single();
        db.EditOccurrence(remove.Id,remove.Start.Date,null,RepeatScope.One);
        var reloaded=new PlannerStore(path);
        Check(Search(reloaded,"2028-02 신규").Length==2 && Search(reloaded,"2028-02-21 신규").Length==0,"deleted one-time exception survives restart");
        var last = new DateTime(2028,2,28);
        reloaded.EditOccurrence(remove.Id,last,null,RepeatScope.Following);
        Check(Search(reloaded,"2028-02-28 신규").Length==1, "a stale occurrence identity cannot delete a different selected day");
        var current = Search(reloaded,"2028-02-28 신규").Single();
        reloaded.EditOccurrence(current.Id,last,null,RepeatScope.Following);
        Check(Search(reloaded,"2028-03 신규").Length==0 && Search(reloaded,"2028-02-14 신규").Length==1,"following deletion preserves the previous recurrence");
        var start=new DateTime(1900,1,1);
        var watch=Stopwatch.StartNew();
        int count=0;
        for (int i=0;i<500;i++) count+=RecurringPlan.Days(start,RecurringPlan.Daily,null,Feb,Feb.AddDays(28)).Count();
        watch.Stop();
        Check(count==14500 && watch.ElapsedMilliseconds<3000,"range iterations seek past 128 years directly (500 queries, "+watch.ElapsedMilliseconds+" ms)");
        var bulkPath=Path.Combine(root,"large.json");
        LocalFile.Write(bulkPath,new PlannerDocument { Appointments=Enumerable.Range(0,160).Select(n=>new PlannerAppointment{Id="b"+n,Title="가상 일일 점검",Day="1900-01-01",Repeat=RecurringPlan.Daily}).ToArray(),Tasks=new PlannerTask[0] });
        var bulk=new PlannerStore(bulkPath);
        var month=new DateTime(2028,2,1);
        watch.Restart();
        var entries=bulk.EventsBetween(month,month.AddDays(28));
        watch.Stop();
        Check(entries.Length==160*29 && entries.Select(e=>e.Id).Distinct().Count()==entries.Length,"160 daily series, only this February: "+entries.Length+" entries in "+watch.ElapsedMilliseconds+" ms");
    }

    private static void ClickMeeting(CalendarView calendar, DateTime day, string title)
    {
        var cell=WindowProbe.All<Border>(calendar).Single(b=>Equals(b.Tag,day));
        var tile=WindowProbe.All<Button>(cell).First(b=>b.IsVisible && (AutomationProperties.GetName(b)??"").Contains(title));
        tile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowProbe.Idle();
    }

    private static void Workflow(string root, Application app)
    {
        var path=Path.Combine(root,"meetings.json");
        var db=Demo(path);
        var prefs=new DesktopPreferences(Path.Combine(root,"view.json"));
        var cfg=prefs.Size.Copy();
        cfg.WeekView=false;
        cfg.DetailView=null;
        prefs.Apply(cfg);
        var archive=new FolderArchive(Path.Combine(root,"자료"));
        using(var cloud=new CloudLibrary(app.Dispatcher,root))
        using(var fx=new ExchangeRateFeed(Path.Combine(root,"fx.json"),new Offline()))
        using(var board=new DashboardView(cloud,db,prefs,new PlannerEditor(db,prefs),archive,fx,delegate{},delegate{},delegate{}))
        {
            var desk=new ProjectDesk(db,cloud,archive,null,d=>{});
            WindowProbe.Isolate(desk);
            typeof(DashboardView).GetField("work",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(board,desk);
            var win=new Window{Content=board,Width=1230,Height=750,Background=Ui.Surface};
            WindowProbe.Isolate(win);
            win.Show();
            WindowProbe.Idle();
            var grid=WindowProbe.All<CalendarView>(board).Single();
            grid.SetDate(April,true);
            WindowProbe.Idle();
            Check(grid.EntriesOn(April).Any(e=>e.Title==Title),"April calendar renders local repeats offline");
            grid.SetDate(Feb,true);
            WindowProbe.Idle();
            Check(grid.EntriesOn(Feb).Count(e=>e.Title==Title)==1 && grid.EntriesOn(new DateTime(2028,2,29)).Any(e=>e.Title=="가상 월말 보고"),"February calendar renders leap-month meetings and reports");
            Check(!WindowProbe.All<Button>(board).Any(b=>Equals(b.Content,"현장 인원")), "desktop navigation has no staffing entry");
            WindowProbe.Snap(win,root,"윤년 달력");
            foreach(var mode in new[]{"일","주","목록"}) {cfg=prefs.Size.Copy();cfg.DetailView=mode;prefs.Apply(cfg);WindowProbe.Idle();Check(grid.EntriesOn(Feb).Any(e=>e.Title==Title),"far meeting in "+mode+" view");}
            cfg=prefs.Size.Copy();
            cfg.DetailView=null;
            cfg.WeekView=true;
            cfg.WeeksBefore=2;
            cfg.WeeksAfter=2;
            prefs.Apply(cfg);
            grid.ShowToday();
            grid.SetDate(Feb,true);
            WindowProbe.Idle();
            Check(grid.VisibleFirst==CalendarView.Monday(Feb).AddDays(-14) && grid.EntriesOn(Feb).Count(e=>e.Title==Title)==1,"rolling five-week view reloads the same occurrence once after Today");
            ClickMeeting(grid,Feb,Title);
            var a=WindowProbe.Named<TextBox>(desk,"안건");
            var decisionField=WindowProbe.Named<TextBox>(desk,"결정 사항");
            var t=WindowProbe.Named<TextBox>(desk,"할 일");
            Check(desk.Title.Contains("회의록") && WindowProbe.All<TextBox>(desk).Count(v=>v.IsVisible)==3 && !WindowProbe.All<Button>(desk).Any(b=>b.IsVisible&&Equals(b.Content,"승인")),
                "one calendar click opens the three-field minutes editor without the approval form");
            a.Text=Agenda;
            decisionField.Text=Decision;
            t.Text=ActionText;
            var share = WindowProbe.All<Button>(desk).Single(b=>Equals(b.Content,"선택한 글 보내기"));
            string sent = null;
            desk.SendSelectedMinutes = value => sent = value;
            decisionField.Focus();
            decisionField.Select(Decision.IndexOf("R03",StringComparison.Ordinal),3);
            WindowProbe.Idle();
            Check(share.IsEnabled, "a selected meeting fragment enables sending to a paired device");
            WindowProbe.Click(desk,"선택한 글 보내기");
            Check(sent == "R03" && a.Text == Agenda && t.Text == ActionText, "sending opens a preview for just the selected text and keeps the draft intact");
            a.Focus();
            a.Select(a.Text.Length,0);
            WindowProbe.Idle();
            Check(!share.IsEnabled, "an empty selection in the next field clears the previous share target");
            var key=desk.InputBindings.OfType<KeyBinding>().Single(b=>b.Key==Key.Enter&&b.Modifiers==ModifierKeys.Control);
            ((RoutedCommand)key.Command).Execute(null,desk);
            WindowProbe.Idle();
            var entry=grid.EntriesOn(Feb).Single(e=>e.Title==Title);
            var saved=new PlannerStore(path).Meeting(entry);
            Check(saved.Agenda==Agenda && saved.Decisions==Decision && saved.NextActions==ActionText && !MeetingReview.Pending(saved), "Ctrl+Enter persists all fields for just this meeting without creating a review or task");
            desk.Width=660;
            desk.Height=590;
            WindowProbe.Idle();
            WindowProbe.Snap(desk,root,"회의록 작성");
            desk.Width=420;
            WindowProbe.Idle();
            Check(a.ActualWidth>210 && WindowProbe.Named<TextBox>(desk,"결정 사항").ActualWidth<=desk.Width,"narrow 420px editor retains usable field widths");
            var file=Path.Combine(root,"회의록 예시.xlsx");
            string suggestion=null;
            desk.MinutesDestination=name=>{suggestion=name;return null;};
            t.Text=ActionText+" (수정)";
            WindowProbe.Click(desk,"Excel로 저장");
            Check(!File.Exists(file)&&t.Text.EndsWith("(수정)"),"canceling file selection preserves the draft");
            desk.MinutesDestination=name=>{suggestion=name;return file;};
            WindowProbe.Click(desk,"Excel로 저장");
            Check(File.Exists(file)&&suggestion=="2028-02-07_"+Title+"_회의록.xlsx" && db.Meeting(entry).NextActions==t.Text,"Excel button exports the current draft with a dated meeting filename");
            ValidateWorkbook(file);
            var literal = db.Meeting(entry).Copy();
            literal.Decisions = "=R03 + 신규 도면 & <X1> 📝";
            var special = Path.Combine(root, "문자 검증.xlsx");
            MeetingMinutesWorkbook.Write(special, entry, literal);
            using (var pkg = Package.Open(special, FileMode.Open, FileAccess.Read))
            using (var reader = new StreamReader(pkg.GetPart(new Uri("/xl/worksheets/sheet1.xml", UriKind.Relative)).GetStream()))
            {
                var content = reader.ReadToEnd();
                var xml = new XmlDocument();
                xml.LoadXml(content);
                var text = xml.GetElementsByTagName("t", "http://schemas.openxmlformats.org/spreadsheetml/2006/main").OfType<XmlElement>().Single(e => e.InnerText == literal.Decisions);
                Check(content.Contains("xml:space=") && ((XmlElement)text.ParentNode.ParentNode).GetAttribute("t")=="inlineStr", "Excel-compatible XML whitespace and literal formula-like text with emoji");
            }
            var bytes=File.ReadAllBytes(file);
            using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None)) {WindowProbe.Click(desk,"Excel로 저장");}
            Check(bytes.SequenceEqual(File.ReadAllBytes(file)) && Directory.GetFiles(root,".*.xlsx").Length==0, "open/locked destination preserves the previous workbook and removes the temporary file");
            WindowProbe.Click(desk,"도면·회신");
            Check(WindowProbe.Named<TextBox>(desk,"받은 회신")!=null,"advanced review opens only when requested");
            WindowProbe.Click(desk,"‹  회의록");
            Check(WindowProbe.Named<TextBox>(desk,"안건").Text.Replace("\r\n","\n")==Agenda,"return from drawing review keeps the minutes");
            desk.Open("회의록",Feb.AddDays(7),"weekly@20280214");
            Check(WindowProbe.Named<TextBox>(desk,"안건").Text=="","the next recurring meeting starts with its own minutes");
            desk.Open("회의록",Feb,entry.Id);
            WindowProbe.Named<TextBox>(desk,"할 일").Text="회신 발송";
            WindowProbe.Click(desk,"달력으로");
            Check(!desk.IsVisible && new PlannerStore(path).Meeting(entry).NextActions=="회신 발송","leaving the minutes saves the draft");
            var before=db.Meeting(entry);
            var other=db.Meeting(entry);
            db.SaveMinutes(entry,before,before.Agenda,"새 결정",before.NextActions);
            db.SaveMinutes(entry,other,"다른 안건",other.Decisions,other.NextActions);
            bool stale=false;
            try{db.SaveMinutes(entry,other,other.Agenda,"충돌 결정",other.NextActions);}catch(PlannerInputException){stale=true;}
            Check(stale&&db.Meeting(entry).Decisions=="새 결정"&&db.Meeting(entry).Agenda=="다른 안건", "parallel edits merge different fields and guard the same field");
            var archiveHit=UnifiedSearch.Find(new CalendarEntry[0],db.Tasks,SearchSource.Archive,"회신 발송",CancellationToken.None,db.WorkMeetings);
            Check(archiveHit.Hits.Length==1&&archiveHit.Hits[0].Meeting.EventId==entry.Id&&archiveHit.Hits[0].Excerpt.Contains("회신 발송"),"search shows the matching line of saved minutes");
            var copy=new PlannerStore(Path.Combine(root,"home.json"));
            copy.MergeTransfer(db.TransferSnapshot(),delegate{});
            Check(copy.Meeting(entry).Agenda=="다른 안건" && copy.MergeTransfer(db.TransferSnapshot(),delegate{})==0,"portable minutes retain all fields and repeated restore is idempotent");
            desk.Close();
            win.Close();
        }
    }

    private static void ValidateWorkbook(string path)
    {
        using(var pkg=Package.Open(path,FileMode.Open,FileAccess.Read))
        {
            var xml=new XmlDocument();
            using(var stream=pkg.GetPart(new Uri("/xl/worksheets/sheet1.xml",UriKind.Relative)).GetStream())xml.Load(stream);
            const string ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var cells=xml.GetElementsByTagName("c",ns).OfType<XmlElement>().ToDictionary(c=>c.GetAttribute("r"));
            Check(cells["B2"].InnerText==Title&&cells["C5"].InnerText==Feb.ToOADate().ToString(CultureInfo.InvariantCulture)&&cells["C6"].InnerText=="09:30 – 10:00"&&cells["C7"].InnerText=="가상 회의실","export contains meeting title, numeric Excel date, time and place");
            Check(cells.Values.Any(c=>c.InnerText=="현지 표기 확인 (Cảm biến quang)")&&cells.Values.Any(c=>c.InnerText==Decision&&c.GetAttribute("t")=="inlineStr")&&xml.GetElementsByTagName("f",ns).Count==0,"multiline Korean and Vietnamese text remain editable workbook values");
            Check(cells.Values.Any(c=>c.InnerText==ActionText+" (수정)"),"export contains the most recent unsaved action");
        }
    }

    [STAThread] private static int Main(string[] args)
    {
        try{
            var root=Directory.CreateDirectory(Path.Combine(args[0],"calendar-minutes")).FullName;
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Periods(root);
            Workflow(root,app);
            app.Shutdown();
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);
        return 1;}
    }
}
