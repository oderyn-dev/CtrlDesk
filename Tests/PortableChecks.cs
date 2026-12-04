using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CtrlDesk;

internal static class PortableChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    private static void Wait(Task task)
    {
        if (!task.IsCompleted)
        {
            var frame = new DispatcherFrame();
            var dispatcher = Dispatcher.CurrentDispatcher;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            timer.Tick += delegate { frame.Continue = false; };
            timer.Start();
            task.ContinueWith(t => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
            try { Dispatcher.PushFrame(frame); } finally { timer.Stop(); }
        }
        if (!task.IsCompleted) throw new TimeoutException();
        task.GetAwaiter().GetResult();
    }

    private static T Get<T>(Task<T> task) { Wait(task); return task.GetAwaiter().GetResult(); }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var root = Path.Combine(args[0], "portable");
            Directory.CreateDirectory(root);
            Run(root);
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    private static void Run(string root)
    {
        var office = Path.Combine(root, "office");
        var home = Path.Combine(root,"home");
        Directory.CreateDirectory(office);
        Directory.CreateDirectory(home);
        var source = new FolderArchive(Path.Combine(office,"이력"));
        var db = new PlannerStore(Path.Combine(office,"planner.json"));
        var date = new DateTime(2026,12,8);
        var key = PlannerStore.DayKey(date);
        var named = "입출력 도면 #2.pdf";
        var original = Path.Combine(office, named);
        File.Copy(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","..","Tests","Fixtures","Portable-R02.pdf")), original);
        var copied = Get(source.ImportAsync(date, new[] { original }, false)).Paths.Single();
        var modified = new DateTime(2026,11,26,4,5,0,DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(copied,modified);
        var digest = ProjectDesk.Digest(copied);
        var folder = Path.Combine(source.WeekPath(date), "현장 사진", "빈 폴더");
        Directory.CreateDirectory(folder);
        var weekFile = Path.Combine(source.WeekPath(date),"인계.txt");
        File.WriteAllText(weekFile, "가상 인계");
        var external = Path.Combine(office,"원본.txt");
        File.WriteAllText(external,"fixture-target-only");
        Get(source.ImportAsync(date,new[]{external},false,true));
        File.WriteAllText(Path.Combine(office,"ai-connection.dat"),"fixture-api-secret");
        db.Save(new PlannerAppointment { Id="meet",Title="가상 고객 도면 회의",Day=key,StartsAt="09:30",Category=WorkCategory.Meeting });
        db.Save(new PlannerAppointment { Id="home",Title="가족 약속",Day=key,Activity=DesignActivity.Family });
        var note = new MeetingRecord { EventId="meet",Day=key,Title="가상 고객 도면 회의",Project="DEMO-71",Question="배선표 확인",
            Files=new[]{new MeetingEvidence{ FileName=named, ArchivedPath=copied, Digest=digest, Revision="R02",Location="시트 E-07",PdfPage=12 }} };
        db.SaveMeeting(note);
        db.AddMeetingAction(note,"도면 회신",date.AddDays(1));
        db.SetColor("meet","blue");
        var legacy = Path.Combine(root,"기록.json");
        db.Backup(legacy);
        var zipFile = Path.Combine(root,"백업.zip");
        var info = Get(PortableBackup.ExportAsync(db,source,zipFile));
        Check(info.Planner.Appointments.Length==2 && info.Planner.Tasks.Length==1 && info.Planner.Meetings.Length==1 && info.Catalog.Files.Length==3 && info.Catalog.Missing.Length==0,
            "transfer preview reports two appointments, one action, one meeting and three archive files");
        Check(info.Contents.Contains("바로가기 1개") && info.Catalog.Folders.Any(d=>d.EndsWith("빈 폴더")), "shortcut and empty weekly folder are identified");
        var oldZipHash=ProjectDesk.Digest(zipFile);
        var prevented=false;
        using(var locked=File.Open(weekFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            try{Get(PortableBackup.ExportAsync(db,source,zipFile));}catch(IOException){prevented=true;}
        }
        Check(prevented && ProjectDesk.Digest(zipFile)==oldZipHash && Directory.GetFiles(root,"*.tmp").Length==0,
            "unreadable source leaves the previous ZIP byte-identical and cleans the pending export");
        using (var input=File.OpenRead(zipFile))
        using (var zip=new ZipArchive(input,ZipArchiveMode.Read))
        using (var r=new StreamReader(zip.GetEntry("planner.json").Open(),Encoding.UTF8))
        {
            var text=r.ReadToEnd();
            Check(!text.Contains("office") && !text.Contains("fixture-api-secret") && !zip.Entries.Any(e=>e.Name=="ai-connection.dat" || e.Name=="원본.txt") &&
                zip.Entries.Any(e=>e.Name==named), "package has relative evidence names and includes the drawing but not keys or shortcut target contents");
        }
        var disabledOffice=Path.Combine(root,"office-unavailable");
        Directory.Move(office,disabledOffice);
        var target=new FolderArchive(Path.Combine(home,"개인 이력"));
        var destination=new PlannerStore(Path.Combine(home,"planner.json"));
        var oldInfo=PortableBackup.Inspect(legacy);
        var manual=new FolderArchive(Path.Combine(home,"직접 옮긴 이력"));
        Directory.CreateDirectory(manual.DayPath(date));
        var manualFile=Path.Combine(manual.DayPath(date),named);
        File.Copy(Path.Combine(disabledOffice,named),manualFile);
        var manualDb=new PlannerStore(Path.Combine(home,"manual.json"));
        var linked=Get(oldInfo.RestoreAsync(manualDb,manual));
        Check(linked.Reconnected==1 && linked.Unresolved.Length==0 && manualDb.Meetings.Single().Files.Single().ArchivedPath==manualFile,
            "an older JSON plus a manually copied archive relinks an existing drawing only when its digest matches");
        var oldResult=Get(oldInfo.RestoreAsync(destination,target));
        Check(oldResult.Records==4 && destination.Meetings.Single().Files.Single().ArchivedPath==null && oldInfo.Catalog.Missing.Length==1,
            "previous record-only JSON imports without following the old computer's absolute paths");
        var edited=destination.Appointment("meet").Copy();
        edited.Title="집에서 적은 제목";
        destination.Save(edited);
        // A different revision already exists with the same name on the destination PC.
        Directory.CreateDirectory(target.DayPath(date));
        var existing=Path.Combine(target.DayPath(date),named);
        File.WriteAllText(existing,"local-revision-R03");
        var prefs=new DesktopPreferences(Path.Combine(home,"layout.json"));
        using (var settings=new AppearanceWindow(prefs,delegate{},null,null,destination,target))
        {
            WindowProbe.Isolate(settings);
            settings.Open();
            WindowProbe.Click(settings,"백업·복원");
            var panel=WindowProbe.All<PortableBackupPanel>(settings).Single();
            Wait(panel.PreviewFile(zipFile));
            WindowProbe.Idle();
            WindowProbe.Click(settings,"프로그램");
            WindowProbe.Click(settings,"백업·복원 열기");
            Check(WindowProbe.All<PortableBackupPanel>(settings).Single()==panel,"selected backup survives visiting another settings tab");
            var confirm=WindowProbe.All<Button>(panel).Single(b=>Equals(b.Content,"이 PC에 복원"));
            confirm.BringIntoView();
            WindowProbe.Idle();
            Check(confirm.IsVisible && confirm.IsEnabled && confirm.Focusable && WindowProbe.Named<TextBlock>(settings,"백업 결과").Text.Contains("회의록 1"),
                "real program settings present scoped counts before the keyboard-focusable restore action");
            WindowProbe.Snap(settings,root,"백업 미리보기");
            settings.Width=Math.Max(settings.MinWidth,480);
            settings.Height=420;
            confirm.BringIntoView();
            WindowProbe.Idle();
            Check(WindowProbe.InClientArea(settings,confirm),"restore remains reachable in the narrow settings window");
            WindowProbe.Snap(settings,root,"백업 좁은 설정");
            WindowProbe.Click(panel,"이 PC에 복원");
            Wait(panel.Operation);
            WindowProbe.Idle();
            Check(WindowProbe.Named<TextBlock>(settings,"백업 결과").Text.Contains("복원 완료"),"restore action reports completion in the normal settings flow");
        }
        var reopened=new PlannerStore(Path.Combine(home,"planner.json"));
        var restored=reopened.Meetings.Single().Files.Single();
        Check(File.GetLastWriteTimeUtc(restored.ArchivedPath)==modified,"restored drawing keeps its original last-modified time");
        Check(reopened.Events.Single(e=>e.Id=="meet").Color=="blue","restored meeting keeps its calendar color");
        Check(File.Exists(restored.ArchivedPath) && FolderArchive.IsWithin(restored.ArchivedPath,target.Root) && restored.ArchivedPath!=existing &&
            digest==ProjectDesk.Digest(restored.ArchivedPath) && File.ReadAllText(existing)=="local-revision-R03", "restored PDF is byte-identical and an existing different revision is preserved");
        Check(reopened.Appointment("meet").Title=="집에서 적은 제목" && reopened.Meetings.Single().ActionIds.Single()==reopened.Tasks.Single().Id &&
            restored.Revision=="R02" && restored.Location=="시트 E-07" && restored.PdfPage==12,
            "legacy records regain the pinned drawing while destination edits, action link, sheet and explicit PDF page survive");
        Check(Directory.Exists(Path.Combine(target.WeekPath(date),"현장 사진","빈 폴더")) && File.Exists(Path.Combine(target.WeekPath(date),"인계.txt")) &&
            Directory.GetFiles(target.DayPath(date),"*.lnk").Length==1,"dropped weekly files, empty folders and shortcuts restore to the original date layout");
        var both=Get(Task.WhenAll(info.RestoreAsync(reopened,target),info.RestoreAsync(reopened,target)));
        Check(both.All(v=>v.Records==0 && v.Added==0 && v.Reused==3) && reopened.Meetings.Single().Files.Length==1 &&
            Directory.GetFiles(target.DayPath(date),"*.pdf").Length==2,"concurrent repeated restore produces no duplicates after restart");
        var changedOnDisk = restored.ArchivedPath;
        File.WriteAllText(changedOnDisk,"modified archived drawing");
        var repair = Get(info.RestoreAsync(reopened,target));
        restored = reopened.Meetings.Single().Files.Single();
        Check(repair.Records==1 && restored.ArchivedPath!=changedOnDisk && ProjectDesk.Digest(restored.ArchivedPath)==digest &&
            File.ReadAllText(changedOnDisk)=="modified archived drawing", "re-import reconnects a changed pinned copy to matching bytes without overwriting the user's file");
        Viewer(root,reopened,target,date,restored);
        Errors(root,info,zipFile,disabledOffice,key);
    }

    private static void Viewer(string root, PlannerStore planner, FolderArchive archive, DateTime date, MeetingEvidence restored)
    {
        var cloud=new CloudLibrary(Dispatcher.CurrentDispatcher,Path.Combine(root,"cloud"));
        var desk=new ProjectDesk(planner,cloud,archive,null,delegate{});
        WindowProbe.Isolate(desk);
        desk.Open("회의·회신",date,"meet");
        WindowProbe.Idle();
        var pin=WindowProbe.All<Button>(desk).Single(b=>b.Content is string && ((string)b.Content).Contains("PDF 12쪽"));
        pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowProbe.Idle();
        Wait(desk.EvidenceOpening);
        var viewer=Application.Current.Windows.OfType<PinnedPdfWindow>().Single();
        Wait(viewer.Ready);
        WindowProbe.Idle();
        var image=WindowProbe.Named<Image>(viewer,"고정 판본 도면");
        Check(image.Source is BitmapSource && WindowProbe.Named<TextBox>(viewer,"PDF 쪽").Text=="12" &&
            WindowProbe.All<TextBlock>(viewer).Any(t=>t.Text.Contains("12 / 12쪽")), "clicking the restored meeting opens the verified R02 drawing at page 12 in the Windows PDF renderer");
        WindowProbe.Snap(viewer,root,"복원한 도면 12쪽");
        WindowProbe.Click(viewer,"이전 쪽");
        Until(()=>WindowProbe.Named<TextBox>(viewer,"PDF 쪽").Text=="11");
        Check(image.Source!=null && WindowProbe.Named<TextBox>(viewer,"PDF 쪽").Text=="11","previous page renders in the same drawing window");
        viewer.Close();
        desk.Close();
        cloud.Dispose();
        Check(PinnedPdfWindow.RequestedPage(new MeetingEvidence{Location="시트 E-07 · PDF 12쪽"})==12 &&
            PinnedPdfWindow.RequestedPage(new MeetingEvidence{Location="시트 E-07"})==1, "legacy page locators work without mistaking the printed sheet number for the physical page");
        var invalid=new MeetingEvidence{ArchivedPath=restored.ArchivedPath,FileName=restored.FileName,Digest=restored.Digest,PdfPage=99};
        var limit=new PinnedPdfWindow(invalid);
        WindowProbe.Isolate(limit);
        limit.Show();
        Wait(limit.Ready);
        Check(WindowProbe.All<TextBlock>(limit).Any(t=>t.Text.Contains("99쪽이 없습니다")) && WindowProbe.Named<TextBox>(limit,"PDF 쪽").Text=="1",
            "a saved page outside the PDF explains the mismatch and displays page one");
        limit.Close();
        invalid.Digest=new string('A',64);
        var wrong=new PinnedPdfWindow(invalid);
        WindowProbe.Isolate(wrong);
        wrong.Show();
        Wait(wrong.Ready);
        Check(WindowProbe.Named<Image>(wrong,"고정 판본 도면").Source==null && WindowProbe.All<Button>(wrong).Any(b=>Equals(b.Content,"기본 PDF 앱")&&!b.IsEnabled),
            "a changed revision is not rendered or launched as the pinned drawing");
        wrong.Close();
    }

    private static void Until(Func<bool> check)
    {
        var limit=DateTime.UtcNow.AddSeconds(15);
        while(!check() && DateTime.UtcNow<limit){WindowProbe.Idle();System.Threading.Thread.Sleep(10);}
        if(!check())throw new TimeoutException();
    }

    private static void Errors(string root, PortableBackup info, string file, string oldHome, string day)
    {
        var emptyRoot=Path.Combine(root,"empty");
        Directory.CreateDirectory(emptyRoot);
        var empty=new PlannerStore(Path.Combine(emptyRoot,"planner.json"));
        var archive=new FolderArchive(Path.Combine(emptyRoot,"이력"));
        var harmless=Get(PortableBackup.ExportAsync(empty,archive,Path.Combine(root,"empty.zip")));
        var result=Get(harmless.RestoreAsync(empty,archive));
        Check(result.Records==0 && result.Added==0 && harmless.Catalog.Files.Length==0,"empty backup previews and restores without synthetic records");
        var replaced=Path.Combine(root,"selected.zip");
        File.Copy(file,replaced);
        var selected=PortableBackup.Inspect(replaced);
        File.Copy(Path.Combine(root,"empty.zip"),replaced,true);
        bool replacedRejected=false;
        try { Get(selected.RestoreAsync(empty,archive)); } catch(InvalidDataException){replacedRejected=true;}
        Check(replacedRejected && empty.Meetings.Length==0,"changing the selected package requires a fresh preview");
        var moved=new PlannerStore(Path.Combine(oldHome,"planner.json"));
        var relocated=new FolderArchive(Path.Combine(oldHome,"이력"));
        var found=Get(PortableBackup.ExportAsync(moved,relocated,Path.Combine(root,"moved.zip")));
        Check(found.Catalog.Missing.Length==0 && !String.IsNullOrEmpty(found.Planner.Meetings.Single().Files.Single().ArchivedPath),
            "a relocated archive reconnects the pinned drawing by digest without the old PC path");
        var soleDrawing=Directory.GetFiles(relocated.Root,"*.pdf",SearchOption.AllDirectories).Single();
        File.Move(soleDrawing,Path.Combine(oldHome,"unavailable-drawing.pdf"));
        var missing=Get(PortableBackup.ExportAsync(moved,relocated,Path.Combine(root,"missing.zip")));
        Check(missing.Catalog.Missing.Length==1 && missing.Planner.Meetings.Single().Files.Single().ArchivedPath==null,
            "missing original evidence is reported explicitly in the exported preview");
        var overlapping=new PlannerStore(Path.Combine(emptyRoot,"blocked.json"));
        var folderInPlace=Path.Combine(emptyRoot,"blocked.json");
        Directory.CreateDirectory(folderInPlace);
        var rollback=new FolderArchive(Path.Combine(emptyRoot,"blocked-archive"));
        bool fail=false;
        try {Get(info.RestoreAsync(overlapping,rollback));}catch(IOException){fail=true;}catch(UnauthorizedAccessException){fail=true;}
        Check(fail && !Directory.Exists(rollback.DayPath(PlannerStore.ParseDay(day))) && overlapping.Meetings.Length==0 &&
            !Directory.GetFiles(emptyRoot,"*.new").Any(),"metadata commit failure rolls back newly placed files and leaves destination records intact");
        var broken=Path.Combine(root,"damaged.zip");
        File.Copy(file,broken);
        using(var stream=File.Open(broken,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        using(var zip=new ZipArchive(stream,ZipArchiveMode.Update))
        using(var contents=zip.Entries.Single(e=>e.Name=="인계.txt").Open()) { contents.Position=0;contents.WriteByte(0); }
        var damaged=PortableBackup.Inspect(broken);
        fail=false;
        try{Get(damaged.RestoreAsync(empty,archive));}catch(InvalidDataException){fail=true;}
        Check(fail && empty.Meetings.Length==0 && !Directory.Exists(archive.DayPath(PlannerStore.ParseDay(day))),
            "damaged attachment aborts before any date file or appointment is published");
        fail=false;
        try{Get(PortableBackup.ExportAsync(empty,archive,Path.Combine(archive.Root,"내부.zip")));}catch(PlannerInputException){fail=true;}
        Check(fail,"export cannot recursively include its own output");
    }
}
