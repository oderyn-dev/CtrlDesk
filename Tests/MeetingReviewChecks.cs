using System;
using System.Globalization;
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
using System.Windows.Input;
using System.Windows.Threading;
using CtrlDesk;

internal static class MeetingReviewChecks
{
    private static readonly DateTime Day = new DateTime(2026, 12, 7);
    private static void Check(bool ok, string explanation)
    { if (!ok) throw new InvalidOperationException(explanation); Console.WriteLine("PASS " + explanation); }
    private static bool Rejected(Action action)
    { try { action(); return false; } catch (PlannerInputException) { return true; } }
    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); }
    }

    private static void Wait(Task task)
    {
        if (!task.IsCompleted)
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            timer.Tick += delegate { frame.Continue = false; };
            timer.Start();
            task.ContinueWith(t => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
            try { Dispatcher.PushFrame(frame); } finally { timer.Stop(); }
        }
        if (!task.IsCompleted) throw new TimeoutException("Review operation did not complete");
        task.GetAwaiter().GetResult();
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var root = Path.Combine(args[0], "meeting-review");
            Directory.CreateDirectory(root);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var file = Path.Combine(root, "planner.json");
            var db = new PlannerStore(file);
            var archive = new FolderArchive(Path.Combine(root, "자료"));
            using (var cloud = new CloudLibrary(app.Dispatcher, root))
            {
                var record = Workflow(root, db, archive, cloud);
                Calendar(root, db, archive, cloud, record.EventId);
                Persistence(root, file, db, archive, record.EventId);
                Failures(root, db, archive, cloud, record.EventId);
                Queue(root, cloud);
            }
            app.Shutdown();
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static MeetingRecord Workflow(string root, PlannerStore db, FolderArchive archive, CloudLibrary cloud)
    {
        db.AddQuickAppointment(Day, "09:30 가상 단자대 도면 검토 회의");
        var entry = db.Events.Single();
        var note = db.Meeting(entry);
        var fixture = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "Tests", "Fixtures", "Portable-R02.pdf"));
        Directory.CreateDirectory(archive.DayPath(Day));
        var copy = Path.Combine(archive.DayPath(Day), "단자대 검토.pdf");
        File.Copy(fixture, copy);
        note.Files = new[] { new MeetingEvidence { FileName = Path.GetFileName(copy), ArchivedPath = copy, Revision = "R02",
            Location = "E-07", PdfPage = 12, Digest = ProjectDesk.Digest(copy) } };
        db.SaveMeeting(note);
        var action = db.AddMeetingAction(note, "가상 출도본 전달", Day.AddDays(5));
        var desk = new ProjectDesk(db, cloud, archive, null, delegate {});
        WindowProbe.Isolate(desk);
        desk.Open("회의·회신", Day, entry.Id);
        WindowProbe.Idle();
        Check(MeetingReview.Status(db.Meeting(entry)) == "" && !WindowProbe.All<Expander>(desk).Any(e => AutomationProperties.GetName(e) == "검토 이력"),
            "a meeting with no question or receipt has no fabricated review state or history");
        WindowProbe.Named<TextBox>(desk, "회신 담당자").Text = "가상 고객 담당";
        WindowProbe.Named<TextBox>(desk, "고객사 · 프로젝트").Text = "DEMO-47";
        WindowProbe.Named<TextBox>(desk, "확인할 질문").Text = "단자대 표기 확인";
        WindowProbe.Named<DatePicker>(desk, "다음 회신 확인일").SelectedDate = Day.AddDays(2);
        WindowProbe.Named<TextBox>(desk, "받은 회신").Text = "검토 중";
        var receiptDetails = WindowProbe.Named<Expander>(desk, "수신 일시 지정");
        receiptDetails.IsExpanded = true;
        WindowProbe.Idle();
        var actualReceipt = WindowProbe.Named<TextBox>(desk, "실제 수신 일시");
        actualReceipt.Text = "2026-02-30 26:15";
        WindowProbe.Click(desk, "회의 기록 저장");
        Check(db.Meeting(entry).ReviewHistory.Length == 0 && WindowProbe.Named<TextBox>(desk, "받은 회신").Text == "검토 중" &&
            WindowProbe.All<TextBlock>(desk).Any(t => t.Text.Contains("수신 일시는")), "invalid receipt time keeps the draft and does not publish a partial receipt");
        actualReceipt.Text = "2026-12-08 14:20 +09:00";
        var binding = desk.InputBindings.OfType<KeyBinding>().Single(b => b.Key == Key.Enter && b.Modifiers == ModifierKeys.Control);
        var command = (RoutedCommand)binding.Command;
        Check(command.CanExecute(null, desk), "Ctrl+Enter is available on the open meeting");
        command.Execute(null, desk);
        WindowProbe.Idle();
        var received = db.Meeting(entry);
        var receipt = received.ReviewHistory.Single();
        Check(MeetingReview.Status(received) == "답장 수신 · 판정 대기" && received.CheckDay == "2026-12-09" && received.Owner == "가상 고객 담당" &&
            receipt.Kind == MeetingReview.Reply && receipt.Text == "검토 중" && receipt.Evidence.Digest == note.Files[0].Digest &&
            receipt.Evidence.ArchivedPath == null && DateTimeOffset.Parse(receipt.RecordedUtc).Offset == TimeSpan.Zero &&
            MeetingReview.ReceiptLabel(receipt.ReceivedAt) == "2026-12-08 14:20 +09:00",
            "the first customer reply records its actual receipt time, owner, follow-up date and exact pinned revision");
        WindowProbe.Click(desk, "회의 기록 저장");
        Check(db.Meeting(entry).ReviewHistory.Length == 1 && !db.Task(action.Id).Done, "saving the same form twice preserves one receipt and the open drawing action");
        WindowProbe.Snap(desk, root, "회신 후 판정 대기");
        desk.Width = 420;
        desk.Height = 440;
        WindowProbe.Idle();
        var change = WindowProbe.All<Button>(desk).Single(b => Equals(b.Content, "수정 요청"));
        change.BringIntoView();
        WindowProbe.Idle();
        Check(change.Focusable && change.IsTabStop && WindowProbe.InClientArea(desk, change), "decision controls wrap into view and remain keyboard reachable at 420 pixels");
        WindowProbe.Named<TextBox>(desk, "받은 회신").Text = "표기 수정 후 재제출 요청";
        WindowProbe.Named<TextBox>(desk, "회신 담당자").Text = "가상 전장 담당";
        WindowProbe.Named<DatePicker>(desk, "다음 회신 확인일").SelectedDate = Day.AddDays(3);
        WindowProbe.Click(desk, "수정 요청");
        var changed = db.Meeting(entry);
        Check(changed.ReviewState == MeetingReview.Changes && changed.ReviewHistory.Length == 3 &&
            changed.ReviewHistory[1].Kind == MeetingReview.Reply && changed.ReviewHistory[2].Kind == MeetingReview.Changes &&
            changed.ReviewHistory[2].Evidence.PdfPage == 12 && changed.CheckDay == "2026-12-10",
            "receipt and request for changes are separate records in one save, with the next designer and check date");
        WindowProbe.Named<ComboBox>(desk, "검토 판본").Text = "R03";
        WindowProbe.Named<TextBox>(desk, "회신 담당자").Text = "가상 고객 담당";
        WindowProbe.Named<DatePicker>(desk, "다음 회신 확인일").SelectedDate = Day.AddDays(4);
        WindowProbe.Click(desk, "재제출");
        var resubmitted = db.Meeting(entry);
        Check(MeetingReview.Status(resubmitted) == "판정 대기" && resubmitted.ReviewHistory.Last().Evidence.Revision == "R03" &&
            resubmitted.ReviewHistory.Last().Evidence.Digest == null && resubmitted.ReviewHistory.First().Evidence.Revision == "R02",
            "resubmitting R03 retains R02 and does not invent a pinned file for a typed revision");
        WindowProbe.Click(desk, "보류");
        WindowProbe.Click(desk, "재개");
        WindowProbe.Click(desk, "승인");
        var approved = db.Meeting(entry);
        Check(approved.ReviewState == MeetingReview.Approved && approved.CheckDay == null && MeetingReview.CheckEntry(approved) == null &&
            !db.Task(action.Id).Done && approved.ReviewHistory.Last().CheckDay == "2026-12-11",
            "only explicit approval retires the scheduled check and keeps the separate drawing action open");
        WindowProbe.Named<TextBox>(desk, "받은 회신").Text = "참고 자료는 별도 전달";
        WindowProbe.Click(desk, "회의 기록 저장");
        Check(db.Meeting(entry).ReviewState == MeetingReview.Approved, "a later informational reply does not reopen an approved decision");
        WindowProbe.Named<TextBox>(desk, "회신 담당자").Text = "가상 현장 담당";
        WindowProbe.Named<DatePicker>(desk, "다음 회신 확인일").SelectedDate = Day.AddDays(5);
        WindowProbe.Click(desk, "재개");
        var reopened = db.Meeting(entry);
        Check(reopened.ReviewState == MeetingReview.Reopened && reopened.CheckDay == "2026-12-12" && reopened.Owner == "가상 현장 담당" &&
            reopened.ReviewHistory.Select(h => h.Kind).SequenceEqual(new[]{MeetingReview.Reply,MeetingReview.Reply,MeetingReview.Changes,
                MeetingReview.Resubmitted,MeetingReview.Held,MeetingReview.Reopened,MeetingReview.Approved,MeetingReview.Reply,MeetingReview.Reopened}),
            "reopening approval creates its own dated handoff; the original approval and hold remain in order");
        var expander = WindowProbe.Named<Expander>(desk, "검토 이력");
        expander.IsExpanded = true;
        WindowProbe.Idle();
        var oldPin = WindowProbe.All<Button>(expander).FirstOrDefault(b => Equals(b.Content, MeetingReview.EvidenceLabel(receipt.Evidence)));
        Check(oldPin != null && MeetingReview.Match(reopened, receipt.Evidence).ArchivedPath == copy,
            "the original R02 and its physical page can be reopened from the review history");
        oldPin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowProbe.Idle();
        Wait(desk.EvidenceOpening);
        var viewer = Application.Current.Windows.OfType<PinnedPdfWindow>().Single();
        Wait(viewer.Ready);
        WindowProbe.Idle();
        Check(WindowProbe.Named<TextBox>(viewer, "PDF 쪽").Text == "12" && WindowProbe.Named<Image>(viewer, "고정 판본 도면").Source != null,
            "opening the earlier decision renders the actual twelfth page of R02");
            viewer.Close();
        desk.Width=720;
        desk.Height=700;
        expander.BringIntoView();
        WindowProbe.Idle();
        WindowProbe.Snap(desk,root,"회의 판정 이력");
        var result=UnifiedSearch.Find(new CalendarEntry[0],new TodoEntry[0],SearchSource.Archive,"DEMO-47 표기 수정 R02",CancellationToken.None,db.WorkMeetings);
        Check(result.Count == 1 && result.Hits[0].Meeting.EventId == entry.Id && result.Hits[0].Excerpt.Contains("표기 수정"), "search finds an earlier revision and superseded reply by project");
        desk.Close();
        return reopened;
    }

    private static void Calendar(string root, PlannerStore db, FolderArchive archive, CloudLibrary cloud, string id)
    {
        var prefs = new DesktopPreferences(Path.Combine(root, "layout.json"));
        var config=prefs.Size.Copy();
        config.Audience=CalendarAudience.Work;
        prefs.Apply(config);
        var cash=Path.Combine(root,"fx.json");
        LocalFile.Write(cash,new ExchangeQuote {Provider="Wise",DongPerWon=20,AsOfUnix=DateTimeOffset.UtcNow.ToUnixTimeSeconds()});
        using (var fx = new ExchangeRateFeed(cash,new Offline()))
        using (var board = new DashboardView(cloud, db, prefs, new PlannerEditor(db,prefs), archive,fx,delegate{},delegate{},delegate{}))
        {
            var window=new Window {Content=board,Width=1250,Height=760,Background=Ui.Surface};
            WindowProbe.Isolate(window);
            window.Show();
            WindowProbe.Idle();
            var calendar=WindowProbe.All<CalendarView>(board).Single();
            var day=Day.AddDays(5);
            calendar.SetDate(day,true);
            WindowProbe.Idle();
            var mark=calendar.EntriesOn(day).Single(e=>e.ReviewMeetingId==id);
            Check(mark.AllDay && mark.ShowAsFree && mark.Title.StartsWith("판정 확인") && !db.Events.Any(e=>e.ReviewMeetingId != null) &&
                !CalendarVisibility.CanConflict(mark), "the right date shows one follow-up without blocking availability or duplicating a meeting");
            WindowProbe.Snap(window,root,"달력의 판정 확인일");
            var desk = new ProjectDesk(db,cloud,archive,null,d=>calendar.SetDate(d,true));
            WindowProbe.Isolate(desk);
            typeof(DashboardView).GetField("work",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(board,desk);
            var tile=WindowProbe.All<Button>(calendar).Single(b=>b.IsVisible && (AutomationProperties.GetName(b)??"").Contains(mark.Title));
            tile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WindowProbe.Idle();
            Check(desk.IsVisible && WindowProbe.Named<TextBox>(desk,"회신 담당자").Text=="가상 현장 담당", "clicking a follow-up opens the original meeting and current owner");
            WindowProbe.Click(desk,"달력으로");
            Check(calendar.SelectedDay==day, "returning from a review keeps the date the user opened");
            config=prefs.Size.Copy();
            config.Audience=CalendarAudience.Life;
            prefs.Apply(config);
            WindowProbe.Idle();
            Check(!calendar.EntriesOn(day).Any(e=>e.ReviewMeetingId==id) &&
                !WindowProbe.All<Button>(board).Any(b=>b.IsVisible && (AutomationProperties.GetName(b)??"").Contains("가상 현장 담당")),
                "family view omits work review markers and review rail details");
            config=prefs.Size.Copy();
            config.Audience=CalendarAudience.Work;
            prefs.Apply(config);
            WindowProbe.Idle();
            desk.Open("회의·회신", day, id);
            WindowProbe.Click(desk,"승인");
            Check(!calendar.EntriesOn(day).Any(e=>e.ReviewMeetingId==id), "approval removes the due marker on the already-open desktop");
            WindowProbe.Named<DatePicker>(desk,"다음 회신 확인일").SelectedDate=day;
            WindowProbe.Click(desk,"재개");
            Check(calendar.EntriesOn(day).Count(e=>e.ReviewMeetingId==id)==1, "reopening refreshes one date marker on the same desktop");
            desk.Close();
            window.Close();
        }
    }

    private static void Persistence(string root,string path,PlannerStore source,FolderArchive archive,string id)
    {
        var reopened = new PlannerStore(path);
        var meeting=reopened.Meetings.Single(m=>m.EventId==id);
        Check(meeting.ReviewState==MeetingReview.Reopened && meeting.ReviewHistory.Count(h=>h.Kind==MeetingReview.Approved)==2 &&
            meeting.Owner=="가상 현장 담당" && meeting.CheckDay=="2026-12-12", "meeting history and current handoff survive restarting the app");
        var file=Path.Combine(root,"회의.zip");
        var export=PortableBackup.ExportAsync(source,archive,file);
        Wait(export);
        var bundle=export.Result;
        var home=new PlannerStore(Path.Combine(root,"home.json"));
        var files=new FolderArchive(Path.Combine(root,"home-files"));
        Wait(bundle.RestoreAsync(home,files));
        var copied=home.Meetings.Single();
        var old=copied.ReviewHistory.First(h=>h.Kind==MeetingReview.Changes);
        Check(copied.ReviewHistory.Length==meeting.ReviewHistory.Length && MeetingReview.Match(copied,old.Evidence).ArchivedPath.StartsWith(files.Root) &&
            File.Exists(MeetingReview.Match(copied,old.Evidence).ArchivedPath), "portable restore reconnects the historical decision to the matching R02 at the new address");
        var local=home.Meeting(home.Events.Single(e=>e.Id==id));
        home.SaveMeetingReview(local,null,MeetingReview.Held,null);
        Wait(bundle.RestoreAsync(home,files));
        Wait(bundle.RestoreAsync(home,files));
        Check(home.Meetings.Single().ReviewState==MeetingReview.Held && home.Meetings.Single().ReviewHistory.Length==meeting.ReviewHistory.Length+1,
            "restoring twice preserves the home decision and does not duplicate history");
        var outgoing = source.Meeting(source.Events.Single(e => e.Id == id));
        source.SaveMeetingReview(outgoing, "가상 회사 측 추가 답장", null, null);
        var updated = PortableBackup.ExportAsync(source, archive, Path.Combine(root, "새 회신.zip"));
        Wait(updated);
        Wait(updated.Result.RestoreAsync(home, files));
        Wait(updated.Result.RestoreAsync(home, files));
        var merged = home.Meetings.Single();
        Check(merged.ReviewState == MeetingReview.Held && merged.Answer == copied.Answer &&
            merged.ReviewHistory.Count(h => h.Text == "가상 회사 측 추가 답장") == 1 && merged.ReviewHistory.Any(h => h.Kind == MeetingReview.Held),
            "later imported receipts extend the audit history while the home decision and local text keep precedence");
    }

    private static void Queue(string root, CloudLibrary cloud)
    {
        var store = new PlannerStore(Path.Combine(root, "queue.json"));
        for (var i = 0; i < 5; i++)
            store.SaveMeeting(new MeetingRecord { EventId = "q" + i, Day = PlannerStore.DayKey(Day), Title = "가상 검토 " + i,
                Question = "판본 확인", CheckDay = i == 4 ? null : PlannerStore.DayKey(Day.AddDays(4-i)) });
        var external = new[] { new CalendarEntry { Id = "q0", Activity = DesignActivity.Family } };
        Check(store.WorkMeetingsFor(external).All(m => m.EventId != "q0"), "known personal calendar entries cannot contribute a review or a follow-up marker");
        var prefs = new DesktopPreferences(Path.Combine(root,"queue-layout.json"));
        var config = prefs.Size.Copy();
        config.Audience=CalendarAudience.Work;
        prefs.Apply(config);
        using (var fx = new ExchangeRateFeed(Path.Combine(root, "fx.json"), new Offline()))
        using (var board = new DashboardView(cloud,store,prefs,new PlannerEditor(store,prefs),new FolderArchive(Path.Combine(root,"queue-files")),fx,delegate{},delegate{},delegate{}))
        {
            var window = new Window { Content = board, Width=1200, Height=720, Background=Ui.Surface };
            WindowProbe.Isolate(window);
            window.Show();
            WindowProbe.Idle();
            var rows = WindowProbe.All<Button>(board).Where(b => b.IsVisible && (AutomationProperties.GetName(b)??"").StartsWith("가상 검토") &&
                (AutomationProperties.GetName(b)??"").Contains("회신 대기")).Select(b=>AutomationProperties.GetName(b)).ToArray();
            Check(rows.Length == 3 && rows[0].Contains("검토 3") && rows[2].Contains("검토 1") &&
                WindowProbe.All<Button>(board).Any(b => b.IsVisible && Equals(b.Content, "업무 진척에서 전체 보기")),
                "the desktop lists the three nearest follow-ups with access to the whole queue");
            window.Close();
        }
    }

    private static void Failures(string root,PlannerStore db,FolderArchive archive,CloudLibrary cloud,string id)
    {
        Check(MeetingReview.ReceiptTime("2026-12-08") == "2026-12-08" && MeetingReview.ReceiptTime("") == null &&
            DateTimeOffset.Parse(MeetingReview.ReceiptTime("2026-12-08 14:20")).Offset == TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026,12,8,14,20,0)),
            "date-only and unstated receipt times stay distinct and local time uses the PC zone at receipt");
        var oldPath=Path.Combine(root,"legacy.json");
        File.WriteAllText(oldPath,CloudJson.Write(new PlannerDocument {Appointments=new PlannerAppointment[0],Tasks=new PlannerTask[0],
            Meetings=new[]{new MeetingRecord{EventId="legacy",Title="기존 회의",Day="2026-12-07",Question="결과",Answer="승인",Owner="가상 담당",CheckDay="2026-12-09"}}}));
        var old=new PlannerStore(oldPath);
        var legacy=old.Meetings.Single();
        Check(MeetingReview.Status(legacy)=="답장 수신 · 판정 대기" && MeetingReview.History(legacy).Single().RecordedUtc==null &&
            MeetingReview.History(legacy).Single().Evidence==null, "even a legacy answer saying approved has no invented decision, receipt timestamp or revision");
        old.SaveMeetingReview(legacy,"추가 회신",null,null);
        Check(old.Meetings.Single().ReviewHistory.Select(x=>x.Text).SequenceEqual(new[]{"승인","추가 회신"}), "recording the next reply keeps the undated legacy reply");
        var entry=db.Events.Single(e=>e.Id==id);
        var stale=db.Meeting(entry);
        var fresh=db.Meeting(entry);
        var pin=fresh.Files.Single();
        var second=new MeetingEvidence {FileName=pin.FileName,Revision=pin.Revision,Location=pin.Location,PdfPage=pin.PdfPage,Digest=new string('F',64)};
        fresh.Files=fresh.Files.Concat(new[]{second}).ToArray();
        db.SaveMeeting(fresh);
        var desk=new ProjectDesk(db,cloud,archive,null,delegate{});
        WindowProbe.Isolate(desk);
        desk.Open("회의·회신",Day,id);
        var picker=WindowProbe.Named<ComboBox>(desk,"검토 판본");
        picker.Text="R02";
        WindowProbe.Named<TextBox>(desk,"받은 회신").Text="다른 판본 확인";
        var before=db.Meeting(entry).ReviewHistory.Length;
        WindowProbe.Click(desk,"회의 기록 저장");
        Check(db.Meeting(entry).ReviewHistory.Length==before && WindowProbe.Named<TextBox>(desk,"받은 회신").Text=="다른 판본 확인" &&
            WindowProbe.All<TextBlock>(desk).Any(t=>t.Text.Contains("목록에서 도면을 선택")), "ambiguous revision text preserves the draft and records no verdict");
        picker.SelectedIndex=1;
        WindowProbe.Idle();
        WindowProbe.Click(desk,"회의 기록 저장");
        Check(db.Meeting(entry).ReviewHistory.Last().Evidence.Digest==second.Digest && db.Meeting(entry).Files.Length==2, "same-name revisions with different hashes can be selected individually");
        desk.Close();
        Check(Rejected(()=>db.SaveMeetingReview(stale,null,MeetingReview.Approved,null)) && db.Meeting(entry).ReviewState!=MeetingReview.Approved,
            "a stale window cannot silently approve a later review");
        var retry=db.Meeting(entry);
        var count=retry.ReviewHistory.Length;
        db.SaveMeetingReview(retry,"중복 확인 시험",null,null);
        db.SaveMeetingReview(retry,"중복 확인 시험",null,null);
        Check(db.Meeting(entry).ReviewHistory.Length==count+1, "replaying the same reply from a stale form adds one receipt");
        var lockPath=Path.Combine(root,"unwritable.json");
        var blocked=new PlannerStore(lockPath);
        Directory.CreateDirectory(lockPath);
        bool failed=false;
        try{blocked.SaveMeetingReview(new MeetingRecord{EventId="blocked",Day="2026-12-07"},"가상 회신",MeetingReview.Approved,null);}
        catch(IOException){failed=true;}catch(UnauthorizedAccessException){failed=true;}
        Check(failed && blocked.Meetings.Length==0, "failed persistence publishes neither half of a reply and decision");
        var invalid=new PlannerDocument{Appointments=new PlannerAppointment[0],Tasks=new PlannerTask[0],
            Meetings=new[]{new MeetingRecord{EventId="invalid",Day="2026-12-07",ReviewHistory=new[]{new MeetingReviewEntry{Kind="typo",Id="x"}}}}};
        bool rejected=false;
        try{PlannerStore.ValidateTransfer(invalid);}catch(InvalidDataException){rejected=true;}
        Check(rejected, "invalid imported review history is rejected before local records are changed");
    }
}
