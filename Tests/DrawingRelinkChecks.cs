using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CtrlDesk;

internal static class DrawingRelinkChecks
{
    private static readonly DateTime Day = new DateTime(2026,12,8);
    private static readonly CancellationToken Never = CancellationToken.None;
    private static readonly string Fixtures = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","..","Tests","Fixtures"));
    private static string Revision(string name) { return Path.Combine(Fixtures,"Relink-"+name+".pdf"); }
    private static void Check(bool ok, string label)
    { if(!ok)throw new InvalidOperationException(label); Console.WriteLine("PASS "+label); }
    private static void Wait(Task task)
    {
        if (task == null) throw new Exception("Missing UI action");
        var until=DateTime.UtcNow.AddSeconds(18);
        while(!task.IsCompleted && DateTime.UtcNow<until) { WindowProbe.Idle(); Thread.Sleep(8); }
        if(!task.IsCompleted)throw new TimeoutException("Drawing operation did not finish");
        task.GetAwaiter().GetResult();
        WindowProbe.Idle();
    }
    private static T Result<T>(Task<T> task) { Wait(task);return task.Result; }
    private static bool Reject(Action action)
    {
        try{action();return false;}
        catch(IOException){return true;}catch(UnauthorizedAccessException){return true;}
        catch(PlannerInputException){return true;}catch(OperationCanceledException){return true;}
    }
    private static string Put(string dir,string name,string revision)
    { Directory.CreateDirectory(dir);var path=Path.Combine(dir,name);File.Copy(Revision(revision),path);return path; }

    private sealed class Scene
    {
        internal readonly string Root, Database, Source, Name="I-O 단자대.pdf";
        internal readonly FolderArchive Archive;
        internal readonly PlannerStore Db;
        internal readonly CalendarEntry Event;
        internal readonly MeetingEvidence Pin;
        internal Scene(string parent,string kind)
        {
            Root=Directory.CreateDirectory(Path.Combine(parent,kind)).FullName;
            Archive=new FolderArchive(Path.Combine(Root,"이력"));
            Database=Path.Combine(Root,"planner.json");
            Db=new PlannerStore(Database);
            Db.AddQuickAppointment(Day,"09:30 가상 고객 도면 회의");
            Event=Db.Events.Single();
            Source=Put(Archive.DayPath(Day),Name,"R02");
            Db.SaveMinutes(Event,Db.Meeting(Event),"가상 안건","가상 결정","가상 회신");
            var note=Db.Meeting(Event);
            Pin=new MeetingEvidence{FileName=Name,ArchivedPath=Source,Revision="R02",Location="E-07",PdfPage=12,Digest=ProjectDesk.Digest(Source)};
            note.Files=new[]{Pin};
            Db.SaveMeetingReview(note,"가상 수신",null,Pin);
        }
        internal string Move(string child)
        {
            var folder=Directory.CreateDirectory(Path.Combine(Archive.Root,child)).FullName;
            var next=Path.Combine(folder,Name);
            File.Move(Source,next);
            return next;
        }
        internal MeetingEvidence Current() { return Db.Meeting(Event).Files.Single(); }
    }

    private static void SearchAndStore(string root)
    {
        var s=new Scene(root,"선택");
        var before=File.ReadAllBytes(s.Database);
        var moved=s.Move("승인본");
        Put(Path.GetDirectoryName(s.Source),s.Name,"R03");
        var duplicate=Put(Path.Combine(s.Archive.Root,"송부본"),s.Name,"R02");
        Put(Path.Combine(s.Archive.Root,FolderArchive.PendingFolder),s.Name,"R02");
        Put(Path.Combine(s.Archive.Root,"참고"),"다른 이름.pdf","R02");
        var suffixed=Put(Path.Combine(s.Archive.Root,"후보"),"I-O 단자대 (2).pdf","R02");
        var locked=Put(Path.Combine(s.Archive.Root,"잠금"),s.Name,"R02");
        var deniedFolder=Path.Combine(s.Archive.Root,"권한 제한");
        Put(deniedFolder,s.Name,"R02");
        var initialAcl=Directory.GetAccessControl(deniedFolder);
        var restrict=Directory.GetAccessControl(deniedFolder);
        restrict.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.ListDirectory,AccessControlType.Deny));
        try
        {
            Directory.SetAccessControl(deniedFolder,restrict);
            using(File.Open(locked,FileMode.Open,FileAccess.Read,FileShare.None))
            {
                var hits=DrawingFiles.Search(s.Archive.Root,s.Pin,Never);
                Check(hits.Paths.Count==3 && hits.Paths.Contains(moved) && hits.Paths.Contains(duplicate) && hits.Paths.Contains(suffixed),
                    "folder search lists verified originals and archive collision names and skips staging and unrelated files");
                Check(hits.Different==1 && hits.Unreadable>=2,"different R03, Windows access-denied folder, and file-sharing failure are accounted for separately from valid matches");
            }
        }
        finally{Directory.SetAccessControl(deniedFolder,initialAcl);}
        Check(File.ReadAllBytes(s.Database).SequenceEqual(before),"search or opening the choice never writes the new location");
        Check(Reject(()=>Result(DrawingFiles.Connect(s.Db,s.Archive,s.Event.Id,s.Pin,s.Source,Never))) &&
            File.ReadAllBytes(s.Database).SequenceEqual(before),"the old same-name R03 is rejected by its bytes without saving");
        using(var cancelled=new CancellationTokenSource())
        {
            cancelled.Cancel();
            Check(Reject(()=>DrawingFiles.Search(s.Archive.Root,s.Pin,cancelled.Token)) &&
                Reject(()=>Result(DrawingFiles.Connect(s.Db,s.Archive,s.Event.Id,s.Pin,moved,cancelled.Token))),"cancelling search and connect makes no durable change");
        }
        var fresh=s.Db.Meeting(s.Event);
        s.Db.SaveMinutes(s.Event,fresh,"수정한 안건",fresh.Decisions,fresh.NextActions);
        var linked=Result(DrawingFiles.Connect(s.Db,s.Archive,s.Event.Id,s.Pin,moved,Never));
        var changed=s.Db.Meeting(s.Event);
        Check(linked.ArchivedPath==moved && changed.Agenda=="수정한 안건" && changed.ReviewHistory.Length==1 &&
            MeetingReview.Match(changed,changed.ReviewHistory.Single().Evidence).ArchivedPath==moved && changed.Files.Length==1,
            "relink changes only one pinned path; intervening minutes and historical review identity are preserved");
        Check(linked.FileName==s.Name && linked.Revision=="R02" && linked.Location=="E-07" && linked.PdfPage==12 && linked.Digest==s.Pin.Digest,
            "the original file label, revision, printed sheet and physical PDF page survive");
        var saved=File.ReadAllBytes(s.Database);
        var conflict=s.Db.Revision;
        Check(Result(DrawingFiles.Connect(s.Db,s.Archive,s.Event.Id,s.Pin,moved,Never)).ArchivedPath==moved && s.Db.Revision==conflict,
            "repeating the same confirmed link is idempotent");
        Check(Reject(()=>Result(DrawingFiles.Connect(s.Db,s.Archive,s.Event.Id,s.Pin,duplicate,Never))) &&
            File.ReadAllBytes(s.Database).SequenceEqual(saved),"a stale chooser cannot replace a newer choice with another identical copy");
        var restarted=new PlannerStore(s.Database);
        var record=restarted.Meeting(s.Event);
        Check(record.Files.Single().ArchivedPath==moved && MeetingReview.Match(record,record.ReviewHistory[0].Evidence).PdfPage==12,
            "the current and historical meeting reference reopen at the chosen copy after restart");
        s.Db.Undo();
        Check(s.Current().ArchivedPath==s.Source && File.Exists(moved) && File.Exists(duplicate),"Undo reverses the pointer and preserves the physical drawings");
        var legacy=s.Pin.WithPath(null);
        legacy.Digest=null;
        Check(Reject(()=>DrawingFiles.Search(s.Archive.Root,legacy,Never)) && Reject(()=>Result(DrawingFiles.Connect(s.Db,s.Archive,s.Event.Id,legacy,moved,Never))),
            "legacy references without any fingerprint cannot adopt a same-name revision");
    }

    private static void ExternalAndZip(string root)
    {
        var s=new Scene(root,"복원");
        var old=s.Move("이전위치");
        var outside=Path.Combine(s.Root,"가상 외장 자료");
        Directory.CreateDirectory(outside);
        var renamed=Path.Combine(outside,"외주 전달본.pdf");
        File.Move(old,renamed);
        File.WriteAllText(Path.Combine(outside,"숨은 업무.txt"),"never export this");
        Put(Path.GetDirectoryName(s.Source),s.Name,"R03");
        var oldBytes=File.ReadAllBytes(s.Database);
        var foreignDigest=ProjectDesk.Digest(renamed);
        using(File.Open(s.Database,FileMode.Open,FileAccess.Read,FileShare.None))
        {
            Check(Reject(()=>Result(DrawingFiles.Connect(s.Db,s.Archive,s.Event.Id,s.Pin,renamed,Never))),"locked planner prevents saving a newly chosen external drawing");
            Check(Directory.GetFiles(s.Archive.DayPath(Day),"*.pdf").Length==1 && ProjectDesk.Digest(renamed)==foreignDigest,
                "failed save removes only the newly staged copy, retaining R03 and the external supplier file");
        }
        Check(File.ReadAllBytes(s.Database).SequenceEqual(oldBytes),"a failed external relink does not alter the planner");
        int filed=0;
        s.Archive.Changed+=delegate{filed++;};
        var newPin=Result(DrawingFiles.Connect(s.Db,s.Archive,s.Event.Id,s.Pin,renamed,Never));
        Check(filed==1,"a copied external pin refreshes the date folder indicator after successful persistence");
        Check(FolderArchive.IsWithin(newPin.ArchivedPath,s.Archive.DayPath(Day)) && newPin.FileName==s.Name &&
            ProjectDesk.Digest(newPin.ArchivedPath)==s.Pin.Digest && ProjectDesk.Digest(s.Source)==ProjectDesk.Digest(Revision("R03")),
            "explicit renamed external PDF is copied into the meeting date and leaves the unrelated same-name R03 intact");
        var count=Directory.GetFiles(s.Archive.DayPath(Day)).Length;
        Check(Result(DrawingFiles.Connect(s.Db,s.Archive,s.Event.Id,s.Pin,renamed,Never)).ArchivedPath==newPin.ArchivedPath &&
            Directory.GetFiles(s.Archive.DayPath(Day)).Length==count,"retry reuses an already verified managed copy of a renamed file");
        var zip=Path.Combine(s.Root,"가상.zip");
        var package=Result(PortableBackup.ExportAsync(s.Db,s.Archive,zip));
        using(var stream=File.OpenRead(zip))using(var content=new ZipArchive(stream,ZipArchiveMode.Read))
        using(var text=new StreamReader(content.GetEntry("planner.json").Open()))
            Check(!text.ReadToEnd().Contains("가상 외장 자료") && !content.Entries.Any(e=>e.Name=="숨은 업무.txt"),
                "portable backup contains relative drawing references and excludes unrelated private files beside the selected external PDF");
        var dest=new PlannerStore(Path.Combine(s.Root,"다른 PC.json"));
        var archive=new FolderArchive(Path.Combine(s.Root,"다른 PC 이력"));
        Result(package.RestoreAsync(dest,archive));
        var restored=dest.Meeting(s.Event);
        var pin=restored.Files.Single();
        Check(ProjectDesk.Digest(pin.ArchivedPath)==s.Pin.Digest && pin.PdfPage==12 && pin.Location=="E-07" &&
            MeetingReview.Match(restored,restored.ReviewHistory.Single().Evidence).ArchivedPath==pin.ArchivedPath,
            "restore on a second synthetic PC reopens the exact R02, physical page and historic review attachment");
        var originalLink=pin.WithPath(@"Z:\retired\legacy\I-O 단자대.pdf");
        var legacy=restored.Copy();
        legacy.Files=new[]{originalLink};
        var legacyFile=Path.Combine(s.Root,"구버전.json");
        LocalFile.Write(legacyFile,new PlannerDocument{Appointments=dest.TransferSnapshot().Appointments,Tasks=new PlannerTask[0],Meetings=new[]{legacy}});
        var oldDb=new PlannerStore(legacyFile);
        Check(Result(DrawingFiles.Connect(oldDb,archive,s.Event.Id,originalLink,pin.ArchivedPath,Never)).ArchivedPath==pin.ArchivedPath,
            "a previous PC's obsolete absolute path relinks using its recorded digest and date");
    }

    private static void ClickPin(ProjectDesk desk)
    {
        var button=WindowProbe.All<Button>(desk).Single(b=>b.IsVisible && Convert.ToString(b.Content).Contains("PDF 12쪽") && Convert.ToString(b.Content).Contains("I-O"));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(desk.EvidenceOpening);
    }

    private static void Screens(string root,Application app)
    {
        var s=new Scene(root,"화면");
        using(var cloud=new CloudLibrary(app.Dispatcher,s.Root))
        {
            var desk=new ProjectDesk(s.Db,cloud,s.Archive,null,delegate{});
            WindowProbe.Isolate(desk);
            desk.Open("회의·회신",Day,s.Event.Id);
            WindowProbe.Idle();
            try
            {
                ClickPin(desk);
                var healthy=app.Windows.OfType<PinnedPdfWindow>().Single();
                Wait(healthy.Ready);
                Check(WindowProbe.Named<Image>(healthy,"고정 판본 도면").Source!=null && !app.Windows.OfType<DrawingRelinkWindow>().Any(),
                    "one click on a healthy pin opens the actual drawing without any repair control");
                    healthy.Close();
                File.Copy(Revision("R02"),s.Source,true);
                Check(ProjectDesk.Digest(s.Source)==s.Pin.Digest,"closing the PDF viewer releases its file mapping immediately for a supplier replacement");
                var moved=s.Move("재배치");
                var other=Put(Path.Combine(s.Archive.Root,"제출본"),s.Name,"R02");
                Put(Path.GetDirectoryName(s.Source),s.Name,"R03");
                var input=WindowProbe.Named<TextBox>(desk,"받은 회신");
                input.Text="작성 중인 회신";
                ClickPin(desk);
                var dialog=app.Windows.OfType<DrawingRelinkWindow>().Single();
                Wait(dialog.Pending);
                var list=WindowProbe.Named<ListBox>(dialog,"회의 당시 판본과 일치하는 파일");
                var confirm=WindowProbe.All<Button>(dialog).Single(b=>Equals(b.Content,"연결하고 열기"));
                Check(list.Items.Count==2 && list.SelectedIndex==-1 && !confirm.IsEnabled && confirm.IsDefault &&
                    !app.Windows.OfType<PinnedPdfWindow>().Any(),"two genuine R02 copies require a location choice; the conflicting R03 never opens");
                dialog.Width=370;
                dialog.Height=398;
                WindowProbe.Idle();
                WindowProbe.Snap(dialog,root,"drawing-relink");
                Check(list.ActualWidth>260 && WindowProbe.All<Button>(dialog).Where(b=>b.IsVisible).All(b=>b.ActualWidth>24),
                    "370-DIP repair window keeps candidate paths and both primary actions readable");
                list.SelectedIndex=1;
                var picked=(string)((ListBoxItem)list.SelectedItem).Tag;
                dialog.PickFolder=delegate{return null;};
                WindowProbe.Click(dialog,"폴더 선택…");
                Check((string)((ListBoxItem)list.SelectedItem).Tag==picked,"canceling the native folder picker retains the current choice");
                var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(dialog),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                dialog.RaiseEvent(escape);
                WindowProbe.Idle();
                Check(!app.Windows.OfType<DrawingRelinkWindow>().Any() && s.Current().ArchivedPath==s.Source && input.Text=="작성 중인 회신",
                    "Escape closes repair, keeping the earlier link and unsaved meeting text intact");
                File.Delete(other);
                ClickPin(desk);
                dialog=app.Windows.OfType<DrawingRelinkWindow>().Single();
                Wait(dialog.Pending);
                list=WindowProbe.Named<ListBox>(dialog,"회의 당시 판본과 일치하는 파일");
                Check(list.Items.Count==1 && String.Equals((string)((ListBoxItem)list.SelectedItem).Tag,moved),"a sole verified candidate is preselected");
                var empty=Directory.CreateDirectory(Path.Combine(s.Root,"빈 폴더")).FullName;
                dialog.PickFolder=delegate{return empty;};
                WindowProbe.Click(dialog,"폴더 선택…");
                Wait(dialog.Pending);
                Check(list.Items.Count==0 && WindowProbe.All<TextBlock>(dialog).Any(t=>t.Text.Contains("찾지 못했습니다")),"an empty selected folder offers the actual file picker");
                dialog.PickFile=()=>s.Source;
                WindowProbe.Click(dialog,"파일 선택…");
                Wait(dialog.Pending);
                Check(list.Items.Count==0 && WindowProbe.All<TextBlock>(dialog).Any(t=>t.Text.Contains("당시 판본과 다릅니다")),"manual selection of the wrong revision stays in the dialog with a precise message");
                dialog.PickFile=()=>moved;
                WindowProbe.Click(dialog,"파일 선택…");
                Wait(dialog.Pending);
                File.Copy(Revision("R03"),moved,true);
                WindowProbe.Click(dialog,"연결하고 열기");
                Wait(dialog.Pending);
                Check(dialog.IsVisible && s.Current().ArchivedPath==s.Source && WindowProbe.All<TextBlock>(dialog).Any(t=>t.Text.Contains("내용이 바뀌었습니다")),
                    "a file changed after preview is rejected at confirmation without changing the meeting");
                File.Copy(Revision("R02"),moved,true);
                var enter=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(list),Environment.TickCount,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                list.RaiseEvent(enter);
                Wait(dialog.Pending);
                Wait(desk.EvidenceOpening);
                Check(enter.Handled,"Enter on the selected keyboard row confirms the verified drawing");
                var viewer=app.Windows.OfType<PinnedPdfWindow>().Single();
                Wait(viewer.Ready);
                Check(WindowProbe.Named<TextBox>(viewer,"PDF 쪽").Text=="12" && WindowProbe.Named<Image>(viewer,"고정 판본 도면").Source!=null &&
                    WindowProbe.All<TextBlock>(viewer).Any(t=>t.Text.Contains("E-07")) && input.Text=="작성 중인 회신" && !app.Windows.OfType<DrawingRelinkWindow>().Any(),
                    "connecting opens the exact drawing at physical page 12 with E-07 and preserves the in-progress reply");
                viewer.Width=650;
                viewer.Height=452;
                WindowProbe.Idle();
                WindowProbe.Snap(viewer,root,"relinked-drawing");
                viewer.Close();
                ClickPin(desk);
                viewer=app.Windows.OfType<PinnedPdfWindow>().Single();
                Wait(viewer.Ready);
                Check(!app.Windows.OfType<DrawingRelinkWindow>().Any(),"the next click from the still-open meeting resolves its new path directly");
                viewer.Close();
            }
            finally{foreach(var win in app.Windows.OfType<Window>().Reverse().ToArray())win.Close();}
        }
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var root=Directory.CreateDirectory(Path.Combine(args[0],"drawing-relink")).FullName;
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            SearchAndStore(root);
            ExternalAndZip(root);
            Screens(root,app);
            app.Shutdown();
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
