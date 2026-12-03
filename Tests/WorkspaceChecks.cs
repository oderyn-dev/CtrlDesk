using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WorkCalendar;

internal static class WorkspaceChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    private static int Main(string[] args)
    {
        try
        {
            var root=Path.Combine(args[0],"workspace");
            Directory.CreateDirectory(root);
            CalendarAndFiles(root);
            ImportedCalendars(root);
            var feeder=FeederLoad.Design(FeederLoad.Quick(10,true,.8m,100),1,1,0,10,208);
            Check(Math.Abs(feeder.DesignAmps-27.757m)<.01m && feeder.Trip>=feeder.DesignAmps && feeder.Breaker==null,"208 V three-phase uses actual line voltage and requires catalog fault data");
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }

    private static void CalendarAndFiles(string root)
    {
        var path=Path.Combine(root,"legacy.json");
        File.WriteAllText(path,"{\"Appointments\":[],\"Tasks\":[{\"Id\":\"old\",\"Title\":\"기존 할 일\"}]}");
        var db=new PlannerStore(path);
        var day=DateTime.Today;var key=PlannerStore.DayKey(day);
        Check(db.Tasks.Single().Id=="old" && db.Meetings.Length==0,"opens legacy planner without adding sample data");
        db.AddQuickAppointment(day,"09:30 설비 회의");
        var first=db.Events.Single();
        var note=db.Meeting(first);
        var archive=new FolderArchive(Path.Combine(root,"archive"));
        string original=Path.Combine(root,"도면.txt");File.WriteAllText(original,"A1 ECO-308");
        string pinned=archive.ImportAsync(day,new[]{original},false).GetAwaiter().GetResult().Paths.Single();
        string revA=ProjectDesk.Digest(pinned);File.WriteAllText(original,"B2 ECO-309");
        var pinned2=archive.ImportAsync(day,new[]{original},false).GetAwaiter().GetResult().Paths.Single();
        Check(pinned!=pinned2 && revA==ProjectDesk.Digest(pinned) && revA!=ProjectDesk.Digest(pinned2),"colliding drawings preserve both filed revisions");
        note.Files=new[]{new MeetingEvidence{ArchivedPath=pinned,FileName="도면.txt",Revision="A1",Location="2쪽",Digest=revA}};
        note.Question="도면 확인";note.Owner="검토자";note.Project="NXARCH-630";note.CheckDay="2027-03-18";
        db.SaveMeeting(note);
        var results=UnifiedSearch.Find(new CalendarEntry[0],new TodoEntry[0],SearchSource.All,
            "NXARCH-630 2027-03-18",CancellationToken.None,db.WorkMeetings);
        Check(results.Count==1 && results.Hits[0].Meeting.EventId==note.EventId && results.Hits[0].Location.Contains(note.Project) &&
            results.Hits[0].Excerpt.Contains("회신 확인 2027-03-18"),"combined project and reply-check dates find the meeting and explain the matched fields");
        var task=db.Task("old").Copy();task.PlannedDay=key;task.DueDay=PlannerStore.DayKey(day.AddDays(3));db.Save(task);
        db.RenameTask(task.Id,"도면 검토");db.SetDone(task.Id,true);
        var again=new PlannerStore(path);
        Check(again.Tasks.Single().Completed && again.Tasks[0].Planned==day && again.Tasks[0].Due==day.AddDays(3) &&
            again.Meetings.Single().Files.Single().Digest==revA,"meetings and separate work/deadline dates survive edits and restart");
        archive.ByWeek=true;archive.LinkImports=true;
        var link=archive.ImportAsync(day,new[]{original}).GetAwaiter().GetResult().Paths.Single();
        Check(Path.GetDirectoryName(link)==archive.WeekPath(day) && Path.GetExtension(link)==".lnk" && File.Exists(original),"weekly archive can store a Windows shortcut");
        var backup=Path.Combine(root,"backup.json");db.Backup(backup);
        Check(new PlannerStore(backup).Meetings.Single().Files.Single().ArchivedPath==pinned,"planner backup carries meeting material references");
        var weekly=new PlannerAppointment{Title="고객 회의",Day=key,Repeat=RecurringPlan.Weekly,RepeatUntil=PlannerStore.DayKey(day.AddDays(28))};
        db.Save(weekly);
        var occ=day.AddDays(7);var one=weekly.Copy();one.Title="단일 회신";one.Day=PlannerStore.DayKey(occ);
        var instance=db.Events.Single(e=>e.Title==weekly.Title && e.Start.Date==occ);
        var history=db.Meeting(instance);history.Files=note.Files;db.SaveMeeting(history);
        db.EditOccurrence(instance.Id,occ,one,RepeatScope.One);
        var moved=db.Events.Single(e=>e.Title=="단일 회신");
        Check(db.Events.Count(e=>e.Title==weekly.Title)==4 && db.Meeting(moved).Files.Single().Digest==revA,"single occurrence detaches with its meeting references");
        var at=day.AddDays(14);var replacement=weekly.Copy();replacement.Day=PlannerStore.DayKey(at);replacement.Title="후속 회의";
        db.EditOccurrence(RecurringPlan.OccurrenceId(weekly.Id,at),at,replacement,RepeatScope.Following);
        Check(db.Events.Count(e=>e.Title=="후속 회의")==3 && db.Events.Count(e=>e.Title==weekly.Title)==1,"following scope preserves preceding series and exceptions");
        var updated=db.Events.First(e=>e.Title=="후속 회의");var all=db.Appointment(updated.Id).Copy();all.Day=PlannerStore.DayKey(updated.Start);all.Title="전체 회신";
        db.EditOccurrence(updated.Id,updated.Start,all,RepeatScope.All);
        Check(db.Events.Count(e=>e.Title=="전체 회신")==3,"all scope updates the selected series only");
        db.EditOccurrence(moved.Id,occ,null,RepeatScope.One);
        db.Undo();Check(db.Events.Any(e=>e.Id==moved.Id),"undo restores a removed meeting");
        db.AssignCrew("현장 A","설치",day,"09:00","12:00");
        bool denied=false;
        try{db.AssignCrew("현장 A","다른 작업",day,"10:00","11:00");}catch(PlannerInputException e){denied=e.Message.Contains("10:00–11:00");}
        Check(denied && db.NextCrewSlot("현장 A",day.AddHours(10),TimeSpan.FromHours(1))==day.AddHours(13),"actual overlapping interval and next slot after lunch");
        db.AssignCrew("현장 B","별도 작업",day,"10:00","11:00");
        var change=db.Appointment(db.Events.Single(e=>e.Worker=="현장 B").Id).Copy();change.Worker="현장 A";
        denied=false;try{db.Save(change);}catch(PlannerInputException){denied=true;}
        Check(denied && new PlannerStore(path).Events.Count(e=>e.Worker=="현장 B")==1,"editor cannot bypass crew overlap and a failed save is atomic");
        change.ShowAsFree=true;db.Save(change);Check(db.Events.Any(e=>e.Worker=="현장 A" && e.ShowAsFree),"free appointments do not block site work");
    }

    private sealed class Reply : HttpMessageHandler
    {
        internal string Calendar;
        internal bool Offline;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(Offline)throw new HttpRequestException("offline");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Calendar,Encoding.UTF8,"text/calendar")});
        }
    }

    private static void ImportedCalendars(string root)
    {
        var date=DateTime.Today;var start=date.ToString("yyyyMMdd");var next=date.AddDays(1).ToString("yyyyMMdd");
        var raw=String.Join("\r\n",new[]{"BEGIN:VCALENDAR","VERSION:2.0","PRODID:-//CtrlDesk//Tests//EN",
            "BEGIN:VEVENT","UID:repeat","DTSTAMP:"+start+"T000000Z","DTSTART;TZID=Asia/Seoul:"+start+"T090000","DURATION:PT1H","RRULE:FREQ=DAILY;COUNT=3",
            "EXDATE;TZID=Asia/Seoul:"+next+"T090000","SUMMARY:회의","END:VEVENT",
            "BEGIN:VEVENT","UID:archive","DTSTART;VALUE=DATE:20200101","DTEND;VALUE=DATE:20200103","SUMMARY:이력","END:VEVENT",
            "BEGIN:VEVENT","UID:timed","DTSTART:"+start+"T003000Z","DURATION:PT45M","SUMMARY:시운전","END:VEVENT",
            "BEGIN:VEVENT","UID:cancel","DTSTART:"+start+"T013000Z","STATUS:CANCELLED","END:VEVENT","END:VCALENDAR",""});
        var entries=ICalendarReader.Read(raw,"file",date);
        var timed=entries.Single(e=>e.Title=="시운전");var repeats=entries.Where(e=>e.Title=="회의").ToArray();
        Check(entries.Length==4 && repeats.Length==2 && repeats[0].Start.ToUniversalTime().Hour==0 && (timed.End-timed.Start).TotalMinutes==45,"ICS reads timezone, recurrence exclusions, cancelled events and durations");
        var archive=entries.Single(e=>e.AllDay);
        Check(archive.OccursOn(new DateTime(2020,1,2)) && !archive.OccursOn(new DateTime(2020,1,3)),"old all-day ICS event retains exclusive end");
        var imported=new PlannerStore(Path.Combine(root,"import.json"));
        Check(imported.ImportCalendar(entries)==4 && imported.ImportCalendar(entries)==0 && imported.Events.Count(e=>e.AllDay)==1,"ICS file import is local and idempotent");
        var fake=new Reply{Calendar=raw};var path=Path.Combine(root,"subscription.dat");
        using(var http=new HttpClient(fake))
        {
            var feed=new CalendarFeed(http,path);
            Check(feed.Refresh("webcal://example.invalid/work").GetAwaiter().GetResult() && feed.Entries.Length==4,"read-only subscription stored after successful parse");
            fake.Offline=true;Check(!feed.Refresh().GetAwaiter().GetResult() && feed.Entries.Length==4,"offline refresh retains last successful subscription");
            var cached=new CalendarFeed(http,path);Check(cached.Configured && cached.Entries.Length==4 && !File.ReadAllText(path).Contains("example.invalid"),"encrypted subscription survives restart offline");
            cached.Remove();Check(!cached.Configured && !File.Exists(path),"removing subscription clears its stored address and events");
        }
    }
}
