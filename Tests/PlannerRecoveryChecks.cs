using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using CtrlDesk;

internal static class PlannerRecoveryChecks
{
    private static readonly DateTime Day = new DateTime(2026, 12, 8);
    private static readonly byte[] Broken = Encoding.UTF8.GetBytes("{\"Appointments\":[");
    private const string Work = "가상 고객 회의", Family = "가상 가족 약속", Todo = "가상 도면 회신";
    private static void Check(bool ok, string name)
    { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); }

    private static PlannerStore Fill(string path)
    {
        var db = new PlannerStore(path);
        db.AddQuickAppointment(Day, "[서울] 09:30 " + Work);
        db.AddQuickAppointment(Day, "[가족] " + Family);
        db.AddQuickTask(Todo);
        var meeting = db.Events.Single(e => e.Title == Work);
        db.SaveMinutes(meeting, db.Meeting(meeting), "가상 안건", "R02 확정", "금요일 회신");
        return db;
    }

    private static bool Reject(Action edit)
    {
        try { edit(); return false; }
        catch (PlannerInputException) { return true; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static void Files(string root)
    {
        var sandbox = Path.Combine(root, "new-profile");
        var path = Path.Combine(sandbox, "planner.json");
        var fresh = new PlannerStore(path);
        Check(fresh.Problem == null && !fresh.HasRecoveryCopies && !Directory.Exists(sandbox), "opening an empty first-run profile creates no file, prompt or recovery directory");
        var db = Fill(path);
        var folder = path + ".recovery";
        var healthy = File.ReadAllBytes(path);
        var copies = db.RecoveryCopies(CalendarAudience.All);
        Check(db.Problem == null && !db.HasRecoveryCopies && copies.Length == 2 && copies[0].Minutes == 1 &&
            copies[0].Appointments == 2 && copies[0].Tasks == 1 && copies[1].Minutes == 0, "two most recent successful saves are distinct and include saved minutes, a family event and a task");
        Check(!Directory.GetFiles(folder).Any(f => Encoding.UTF8.GetString(File.ReadAllBytes(f)).Contains(Family)) &&
            !copies.Any(c => c.Name.Contains(Work)), "automatic snapshots are protected by Windows and filenames contain no event or customer names");
        var restart = new PlannerStore(path);
        Check(restart.Problem == null && !restart.HasRecoveryCopies && File.ReadAllBytes(path).SequenceEqual(healthy), "healthy restart uses normal files and makes no changes");

        var damaged = File.ReadAllBytes(path).Take(47).ToArray();
        File.WriteAllBytes(path, damaged);
        var failed = new PlannerStore(path);
        var preview = failed.RecoveryCopies(CalendarAudience.Work);
        var life = failed.RecoveryCopies(CalendarAudience.Life);
        Check(failed.Problem != null && failed.HasRecoveryCopies && !failed.CanUndo && preview[0].Appointments == 1 &&
            preview[0].Minutes == 1 && life[0].Appointments == 1 && life[0].Tasks == 0 && life[0].Minutes == 0,
            "damage exposes only counts belonging to the selected work or life view");
        Check(Reject(() => failed.AddQuickTask("not written")) && File.ReadAllBytes(path).SequenceEqual(damaged) &&
            !Directory.GetFiles(folder,"damaged-*").Any(), "opening previews and rejected edits leave the original damage exactly intact");
        var ciphertext = File.ReadAllBytes(Path.Combine(folder, preview[0].Name));
        File.WriteAllText(path + ".crash.pending", "incomplete replacement");
        File.WriteAllText(Path.Combine(folder, "unfinished.cds.pending"), "incomplete snapshot");
        File.WriteAllText(Path.Combine(folder, "foreign.cds"), "other file");
        var resumed = new PlannerStore(path);
        var latest = resumed.RecoveryCopies(CalendarAudience.All).First();
        Check(latest.Name == preview[0].Name && resumed.RecoveryCopies(CalendarAudience.All).Length == 2,
            "restart ignores both primary and snapshot stages interrupted before their atomic rename");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var locked = new PlannerStore(path);
            Check(locked.Problem != null && !locked.HasRecoveryCopies && Reject(() => resumed.RestorePlanner(latest)),
                "a locked file offers reread only and an already-open recovery cannot replace it");
        }
        using (File.Open(Path.Combine(folder, latest.Name), FileMode.Open, FileAccess.Read, FileShare.None))
            Check(Reject(() => resumed.RestorePlanner(latest)) && resumed.RecoveryCopies(CalendarAudience.All).Length == 1,
                "a locked copy leaves the primary intact and keeps another copy available");
        Check(resumed.RestorePlanner(latest) && resumed.Problem == null && !resumed.CanUndo &&
            File.ReadAllBytes(path).SequenceEqual(healthy) && File.ReadAllBytes(Directory.GetFiles(folder,"damaged-*.json").Single()).SequenceEqual(damaged) &&
            File.ReadAllBytes(Path.Combine(folder, latest.Name)).SequenceEqual(ciphertext), "explicit restore atomically preserves the damaged original and exact bytes of the healthy snapshot");
        restart = new PlannerStore(path);
        var eventRow = restart.Events.Single(e => e.Title == Work);
        Check(restart.Events.Any(e => e.Title == Family) && restart.Tasks.Single().Title == Todo && restart.Meeting(eventRow).Decisions == "R02 확정" &&
            Reject(() => restart.RestorePlanner(latest)), "reopening the recovered planner preserves all records and disallows repeat restore over healthy changes");

        var archive = new FolderArchive(Path.Combine(root, "이력"));
        var zipFile = Path.Combine(root, "portable.zip");
        Task.Run(() => PortableBackup.ExportAsync(restart, archive, zipFile)).GetAwaiter().GetResult();
        using (var file = File.OpenRead(zipFile))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            Check(zip.GetEntry("planner.json") != null && zip.Entries.All(e => !e.FullName.Contains(".recovery") &&
                !e.Name.StartsWith("damaged-") && !e.Name.EndsWith(".cds")), "portable ZIP exports current records and excludes recovery history and the damaged original");
        File.Delete(path);
        var missing = new PlannerStore(path);
        var older = missing.RecoveryCopies(CalendarAudience.All).Last();
        Check(missing.Problem != null && missing.HasRecoveryCopies && !File.Exists(path) && missing.RestorePlanner(older) &&
            new PlannerStore(path).Meetings.Length == 0 && Directory.GetFiles(folder, "damaged-*").Length == 1,
            "a missing primary offers explicit restoration to an older save without manufacturing a damaged original");
        File.Delete(path);
        foreach (var file in Directory.GetFiles(folder, "*.cds").Where(f => Path.GetFileName(f) != "foreign.cds"))
            File.WriteAllText(file, "unreadable");
        var unavailable = new PlannerStore(path);
        Check(unavailable.Problem != null && !unavailable.HasRecoveryCopies && Reject(() => unavailable.AddQuickTask("unwanted")),
            "a missing primary with only unreadable copies cannot silently become a new account");
        var invalid = Path.Combine(root, "invalid.json");
        foreach (var bad in new[]{"{}", "null", "[]", "{\"Appointments\":null,\"Tasks\":null}"})
        {
            File.WriteAllText(invalid, bad);
            var badDb = new PlannerStore(invalid);
            Check(badDb.Problem != null && !badDb.HasRecoveryCopies && Reject(() => badDb.AddQuickTask("unused")) && File.ReadAllText(invalid) == bad,
                "invalid legacy input cannot masquerade as a writable empty planner: " + bad);
        }
        File.WriteAllText(invalid, "{\"Tasks\":[{\"Id\":\"old\",\"Title\":\"기존 할 일\",\"Personnel\":\"private staffing\"}]}", new UTF8Encoding(true));
        var legacy = new PlannerStore(invalid);
        var original = File.ReadAllBytes(invalid);
        Check(legacy.Problem == null && legacy.Tasks.Single().Title == "기존 할 일" && File.ReadAllBytes(invalid).SequenceEqual(original) &&
            !Directory.Exists(invalid + ".recovery"), "legacy BOM and one-list planner opens without rewriting or backing up obsolete personal fields");
        legacy.AddQuickTask("새 할 일");
        Check(!File.ReadAllText(invalid).Contains("staffing") && legacy.RecoveryCopies(CalendarAudience.All).First().Tasks == 2, "upgraded save retains legitimate records but drops removed staffing metadata");
    }

    private static void Conflicts(string root)
    {
        var path = Path.Combine(root, "conflicts.json");
        var db = Fill(path);
        var folder = path + ".recovery";
        var concurrent = new PlannerStore(path);
        db.AddQuickTask("다른 창에서 저장");
        var last = File.ReadAllBytes(path);
        Check(Reject(() => concurrent.AddQuickTask("오래된 문서")) && concurrent.Tasks.Any(t => t.Title == "다른 창에서 저장") &&
            File.ReadAllBytes(path).SequenceEqual(last), "a stale editor rereads the newer good file and cannot silently overwrite it");
        File.WriteAllBytes(path, Broken);
        Check(Reject(() => db.Undo()) && !db.CanUndo && File.ReadAllBytes(path).SequenceEqual(Broken), "undo after external damage cannot overwrite a corrupt original with an old in-memory version");
        var recovery = new PlannerStore(path);
        var selection = recovery.RecoveryCopies(CalendarAudience.All).First();
        using (new FileStream(path + ".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,4096,FileOptions.DeleteOnClose))
            Check(Reject(() => recovery.RestorePlanner(selection)) && File.ReadAllBytes(path).SequenceEqual(Broken), "a concurrent app writer blocks restoration before staging");
        File.WriteAllText(path, "new damage");
        Check(Reject(() => recovery.RestorePlanner(selection)) && File.ReadAllText(path) == "new damage" && !Directory.GetFiles(folder,"damaged-*").Any(),
            "changes to an already corrupt primary require another preview");
        Check(Reject(() => recovery.RestorePlanner(selection)), "the old choice cannot authorize replacement after the source fingerprint changed");
        selection = recovery.RecoveryCopies(CalendarAudience.All).First();
        File.WriteAllBytes(path, last);
        Check(!recovery.RestorePlanner(selection) && recovery.Problem == null && !Directory.GetFiles(folder, "damaged-*").Any() &&
            File.ReadAllBytes(path).SequenceEqual(last), "a healthy repair by another process wins without quarantine or replacement");

        File.WriteAllBytes(path, Broken);
        recovery = new PlannerStore(path);
        var listings = recovery.RecoveryCopies(CalendarAudience.All);
        File.Copy(Path.Combine(folder,listings[1].Name),Path.Combine(folder,listings[0].Name),true);
        Check(Reject(() => recovery.RestorePlanner(listings[0])) && File.ReadAllBytes(path).SequenceEqual(Broken), "a changed but decryptable snapshot must be selected again");
        File.WriteAllBytes(Path.Combine(folder,listings[0].Name),new byte[]{1,2,3});
        recovery = new PlannerStore(path);
        Check(recovery.HasRecoveryCopies && recovery.RecoveryCopies(CalendarAudience.All).Single().Name == listings[1].Name,
            "invalid or foreign encrypted content is skipped without losing the previous good choice");
        var outside = recovery.RecoveryCopies(CalendarAudience.All).Single();
        outside.Name = "../elsewhere";
        Check(Reject(() => recovery.RestorePlanner(outside)), "a selection cannot address a file outside its own recovery folder");

        var denied = Path.Combine(root, "denied.json");
        File.WriteAllText(denied + ".recovery", "blocks directory");
        var writable = new PlannerStore(denied);
        writable.AddQuickTask(Todo);
        Check(writable.Tasks.Length == 1 && writable.RecoveryWarning != null && new PlannerStore(denied).Tasks.Length == 1,
            "secondary snapshot failure warns without rolling back or duplicating a successful primary save");
        File.Delete(denied + ".recovery");
        writable.AddQuickTask("회신 후속");
        Check(writable.RecoveryWarning == null && writable.RecoveryCopies(CalendarAudience.All).First().Tasks == 2, "a later successful write resumes automatic recovery copies");
    }

    private static void Retention(string root)
    {
        var path = Path.Combine(root, "rotation.json");
        var db = new PlannerStore(path);
        db.AddQuickTask(Todo);
        var bytes = File.ReadAllBytes(path);
        var folder = path + ".recovery";
        var today = DateTime.Today.AddHours(10).ToUniversalTime();
        File.WriteAllText(Path.Combine(folder, "damaged-preserved.json"), "original");
        File.WriteAllText(Path.Combine(folder, "unrelated.cds"), "manual");
        for (int ago=9; ago>=0; ago--)
            for (int hour=0; hour<4; hour++) db.RememberPlanner(bytes, today.AddDays(-ago).AddHours(hour));
        var copies = db.RecoveryCopies(CalendarAudience.All);
        Check(copies.Length == 14 && copies.GroupBy(c => c.SavedUtc.ToLocalTime().Date).Count() == 7 && copies.GroupBy(c => c.SavedUtc.ToLocalTime().Date).All(g => g.Count() == 2) &&
            File.ReadAllText(Path.Combine(folder,"damaged-preserved.json")) == "original" && File.ReadAllText(Path.Combine(folder,"unrelated.cds")) == "manual",
            "frequent same-day saves retain two copies on each of seven save days while preserving unrelated and quarantined files");
        var tick = today.AddDays(1);
        for (int index=0; index<4; index++) db.RememberPlanner(bytes, tick);
        var ties = db.RecoveryCopies(CalendarAudience.All);
        Check(ties[0].SavedUtc == tick.AddTicks(3) && ties[1].SavedUtc == tick.AddTicks(2), "rapid saves with an identical clock value still have a deterministic newest snapshot");
        var otherDay = ties.Last();
        var before = File.ReadAllBytes(Path.Combine(folder, otherDay.Name));
        File.WriteAllBytes(path,Broken);
        var damaged = new PlannerStore(path);
        damaged.RestorePlanner(damaged.RecoveryCopies(CalendarAudience.All)[0]);
        Check(File.ReadAllBytes(Path.Combine(folder,otherDay.Name)).SequenceEqual(before), "restoring the most recent save leaves another day's protected copy byte-identical");
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        { return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); }
    }

    private static void Screen(string root, Application app)
    {
        var prefs = new DesktopPreferences(Path.Combine(root, "screen-layout.json"));
        var config = prefs.Size.Copy();
        config.Audience = CalendarAudience.Work;
        prefs.Apply(config);
        var path = Path.Combine(root,"screen.json");
        Fill(path);
        File.WriteAllBytes(path, Broken);
        var db = new PlannerStore(path);
        using (var cloud = new CloudLibrary(app.Dispatcher, root))
        using (var feed = new ExchangeRateFeed(Path.Combine(root,"exchange.json"),new Offline()))
        using (var board = new DashboardView(cloud,db,prefs,new PlannerEditor(db,prefs),new FolderArchive(Path.Combine(root,"archive")),feed,delegate{},delegate{},delegate{}))
        {
            var win = new Window{Width=1100, Height=720, Content=board, Background=Ui.Surface};
            WindowProbe.Isolate(win);
            win.Show();
            WindowProbe.Idle();
            try
            {
                WindowProbe.Click(board,"정상 사본 보기…");
                var dialog = app.Windows.OfType<PlannerRecoveryWindow>().Single();
                var rows = WindowProbe.Named<ListBox>(dialog,"저장된 정상 사본");
                var captions = String.Join(" ", rows.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName));
                Check(rows.Items.Count==2 && rows.SelectedIndex==0 && captions.Contains("회의록 1") && !captions.Contains(Family) && !captions.Contains(Work),
                    "calendar opens one native recovery window with most recent selection, an explicit restore action and private titles hidden");
                WindowProbe.Snap(dialog, root, "planner-recovery");
                config=prefs.Size.Copy();
                config.Audience=CalendarAudience.Life;
                prefs.Apply(config);
                WindowProbe.Idle();
                Check(rows.Items.OfType<ListBoxItem>().All(i=>AutomationProperties.GetName(i).Contains("회의록 0")), "an open preview refreshes its counts when the user switches to the life view");
                var escape = new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(dialog),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                dialog.RaiseEvent(escape);
                WindowProbe.Idle();
                Check(!app.Windows.OfType<PlannerRecoveryWindow>().Any() && File.ReadAllBytes(path).SequenceEqual(Broken), "keyboard cancel returns to the calendar without changing the damaged file");
                WindowProbe.Click(board,"정상 사본 보기…");
                dialog=app.Windows.OfType<PlannerRecoveryWindow>().Single();
                using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None)) WindowProbe.Click(dialog,"이 사본으로 복구");
                Check(dialog.IsVisible && WindowProbe.All<TextBlock>(dialog).Any(t=>t.Text.Contains("다시 시도")), "failed restore leaves the recovery window open with a retry hint");
                WindowProbe.Click(dialog,"이 사본으로 복구");
                Check(!app.Windows.OfType<PlannerRecoveryWindow>().Any() && !WindowProbe.All<Button>(board).Any(b=>b.IsVisible&&Equals(b.Content,"정상 사본 보기…")) &&
                    db.Events.Length==2 && db.Tasks.Length==1 && db.Meetings.Length==1, "successful retry closes recovery, refreshes the calendar and removes its exceptional control");
            }
            finally { win.Close(); }
        }
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var root=Directory.CreateDirectory(Path.Combine(args[0],"planner-recovery")).FullName;
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Files(root);
            Conflicts(root);
            Retention(root);
            Screen(root,app);
            app.Shutdown();
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
