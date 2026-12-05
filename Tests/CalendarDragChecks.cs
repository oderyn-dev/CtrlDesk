using System;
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
using System.Windows.Threading;
using CtrlDesk;

internal static class CalendarDragChecks
{
    private const string Format = "CtrlDesk.LocalAppointment";
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly DateTime SourceDay = new DateTime(2026, 12, 31), Target = new DateTime(2027, 1, 4);

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)); }
    }

    private static CalendarEntry At(string id, double start, double end)
    {
        return new CalendarEntry { Id=id, Start=Target.AddHours(start), End=Target.AddHours(end), IsLocal=true };
    }

    private static void Intervals()
    {
        var source = At("A", 9.5, 10.5);
        var proposal = source.Copy();
        source.Start = source.Start.AddDays(-4);
        source.End = source.End.AddDays(-4);
        var busy = At("B", 10, 11);
        Func<CalendarEntry[],string> ranges = list => String.Join(", ", CalendarVisibility.MoveConflicts(source, proposal, list));
        Check(ranges(new[]{ busy, At("C",10.25,10.75) }) == "10:00–10:30", "only actual intersection is shown and nested conflicts merge");
        Check(ranges(new[]{ At("end",9,9.5),At("start",10.5,11),At("irrelevant",12,16),At("also-irrelevant",13,14) }) == "", "touching endpoints and unrelated pairs do not warn");
        Check(ranges(new[]{ At("point",9.5,9.5),At("middle",10,10),At("endpoint",10.5,10.5) }) == "09:30, 10:00", "start-only appointments use actual instants");
        proposal.End = proposal.Start;
        Check(ranges(new[]{At("same-start",9.5,9.5),At("ends",9,9.5)}) == "09:30", "two simultaneous start-only entries conflict once");
        proposal.End = proposal.Start.AddHours(1);
        foreach (var item in new[]{At("free",10,11),At("memo",10,11),At("task",10,11),At("week",10,11)})
        {
            item.ShowAsFree=item.Id=="free";
            item.IsTask=item.Id=="task";
            item.WeekOnly=item.Id=="week";
            if (item.Id=="memo") item.Category=WorkCategory.Note;
            Check(ranges(new[]{item})=="", item.Id+" does not reserve the destination");
        }
        var all = At("opaque",0,24);
        all.AllDay=true;
        Check(ranges(new[]{all})=="","ordinary all-day annotation does not claim a timed conflict");
        all.SubscriptionKey="sample";
        Check(ranges(new[]{all})=="09:30–10:30","opaque all-day feed blocks the proposed time");
        proposal.ShowAsFree=true;
        Check(ranges(new[]{busy})=="","moving a free reference does not warn");
        proposal.ShowAsFree=false;
        proposal.Start=Target.AddHours(23.5);
        proposal.End=Target.AddHours(24.5);
        Check(ranges(new[]{At("night",24.25,25)})=="1/5 00:15–00:30" && CalendarVisibility.ClockRange(proposal.Start,proposal.End,Target)=="23:30–1/5 00:30","overnight preview names the following date and clips at the projected end");
        Check(CalendarVisibility.ClockRange(Target.AddHours(23),Target.AddDays(1),Target)=="23:00–24:00","midnight boundary is readable");
        source.Start=proposal.Start;
        source.End=proposal.End;
        Check(ranges(new[]{source})=="","moving source cannot conflict with itself");
    }

    private static PlannerAppointment Add(PlannerStore db,string id,string title,DateTime day,string start,string end,DesignActivity activity)
    {
        var item=new PlannerAppointment {Id=id,Title=title,Day=PlannerStore.DayKey(day),StartsAt=start,EndsAt=end,Activity=activity};
        db.Save(item);
        return item;
    }

    private static Border Cell(CalendarView grid,DateTime day)
    { return WindowProbe.All<Border>(grid).Single(c=>Equals(c.Tag,day)); }

    private static T Field<T>(CalendarView grid,string name)
    { return (T)typeof(CalendarView).GetField(name,Instance).GetValue(grid); }

    private static DataObject Arm(CalendarView grid,CalendarEntry entry)
    {
        typeof(CalendarView).GetField("moving",Instance).SetValue(grid,entry);
        var data = new DataObject();
        data.SetData(Format,entry.Id);
        return data;
    }

    private static DragEventArgs Route(Border target, IDataObject data, RoutedEvent route, DragDropEffects effects=DragDropEffects.Move)
    {
        var ctor=typeof(DragEventArgs).GetConstructors(Instance).Single(c=>c.GetParameters().Length==5);
        var e=(DragEventArgs)ctor.Invoke(new object[]{data,DragDropKeyStates.LeftMouseButton,effects,target,new Point(8,8)});
        e.RoutedEvent=route;
        target.RaiseEvent(e);
        WindowProbe.Idle();
        return e;
    }

    private static void Cancel(CalendarView grid,CalendarEntry source)
    {
        var tile=WindowProbe.All<Button>(Cell(grid,source.Start.Date)).First(b=>(AutomationProperties.GetName(b)??"").Contains(source.Title));
        var e=(QueryContinueDragEventArgs)typeof(QueryContinueDragEventArgs).GetConstructors(Instance).Single()
            .Invoke(new object[]{ true, DragDropKeyStates.LeftMouseButton });
        e.RoutedEvent=DragDrop.QueryContinueDragEvent;
        tile.RaiseEvent(e);
        Check(e.Action==DragAction.Cancel && e.Handled && Field<CalendarEntry>(grid,"moving")==null && Field<Border>(grid,"dropTarget")==null,
            "WPF Escape on the source cancels and releases the destination");
    }

    private static void Workflow(string root, Application app)
    {
        var path=Path.Combine(root,"planner.json");
        var db=new PlannerStore(path);
        var meeting=Add(db,"local","가상 고객 회의",SourceDay,"09:30","10:30",DesignActivity.CustomerMeeting);
        Add(db,"private","가상 비공개 면담",Target,"10:00","11:00",DesignActivity.Family);
        var earlier=SourceDay.AddDays(-8);
        var repeat=Add(db,"weekly","주간 도면 회의",earlier,"15:00","16:00",DesignActivity.Drawing);
        repeat=repeat.Copy();
        repeat.Repeat=RecurringPlan.Weekly;
        db.Save(repeat);
        var prefs=new DesktopPreferences(Path.Combine(root,"screen.json"));
        var size=prefs.Size.Copy();
        size.WeekView=true;
        size.WeeksBefore=2;
        size.WeeksAfter=2;
        size.Audience=CalendarAudience.Work;
        prefs.Apply(size);
        var archive=new FolderArchive(Path.Combine(root,"자료"));
        using(var cloud=new CloudLibrary(app.Dispatcher,root))
        using(var fx=new ExchangeRateFeed(Path.Combine(root,"fx.json"),new Offline()))
        using(var board=new DashboardView(cloud,db,prefs,new PlannerEditor(db,prefs),archive,fx,delegate{},delegate{},delegate{}))
        {
            var win=new Window{Content=board,Width=1210,Height=752,Background=Ui.Surface};
            WindowProbe.Isolate(win);
            win.Show();
            WindowProbe.Idle();
            try
            {
                var grid=WindowProbe.All<CalendarView>(board).Single();
                grid.SetDate(SourceDay,true);
                WindowProbe.Idle();
                var source=grid.EntriesOn(SourceDay).Single(e=>e.Id==meeting.Id);
                var original=File.ReadAllBytes(path);
                var data=Arm(grid,source);
                var target=Cell(grid,Target);
                var footer=Field<TextBlock>(grid,"selection");
                Check(Route(target,data,DragDrop.PreviewDragEnterEvent).Effects==DragDropEffects.Move,"cross-year destination accepts a local appointment");
                var status=AutomationProperties.GetItemStatus(target);
                Check(status.Contains("1월 4일 (월)") && status.Contains("09:30–10:30") && status.Contains("겹침 10:00–10:30") && footer.Text.Contains("10:00–10:30"),"visible cell, footer and accessible status show the exact proposed conflict before drop");
                Check(!status.Contains("면담") && !footer.Text.Contains("면담") && File.ReadAllBytes(path).SequenceEqual(original),"work preview reveals no private title and writes nothing");
                WindowProbe.Snap(win,root,"calendar-drag-preview");
                var hint=Field<Border>(grid,"dropHint");
                Route(target,data,DragDrop.PreviewDragOverEvent);
                Check(ReferenceEquals(hint,Field<Border>(grid,"dropHint")) && !Field<DispatcherTimer>(grid,"dragHold").IsEnabled,"stationary drag reuses preview without starting the file dwell timer");
                var empty=Cell(grid,Target.AddDays(1));
                Route(empty,data,DragDrop.PreviewDragOverEvent);
                Check(footer.Text.Contains("1월 5일") && footer.Text.Contains("겹치는 일정 없음") && !AutomationProperties.GetItemStatus(target).Contains("겹침"),"empty day updates immediately and clears the previous outline");
                Cancel(grid,source);
                Check(Route(empty,data,DragDrop.PreviewDropEvent).Effects==DragDropEffects.None && File.ReadAllBytes(path).SequenceEqual(original),"a canceled operation cannot write even if a late drop arrives");
                data=Arm(grid,source);
                var foreign=new DataObject();
                foreign.SetData(Format,"other-id");
                Check(Route(target,foreign,DragDrop.PreviewDragOverEvent).Effects==DragDropEffects.None && Route(target,data,DragDrop.PreviewDropEvent,DragDropEffects.Copy).Effects==DragDropEffects.None,"wrong payload and copy-only source cannot move an appointment");
                using(var held=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None))
                    Check(Route(target,data,DragDrop.PreviewDropEvent).Effects==DragDropEffects.None && grid.SelectedDay==SourceDay && footer.Text.Contains("원래 날짜"),"locked file reports failure and keeps selection");
                Check(File.ReadAllBytes(path).SequenceEqual(original) && db.Appointment(source.Id).Day==PlannerStore.DayKey(SourceDay),"failed move preserves disk and in-memory source");
                Check(Route(target,data,DragDrop.PreviewDropEvent).Effects==DragDropEffects.Move && grid.SelectedDay==Target,"deliberate drop allows a warned overlap and selects the destination");
                var stored=new PlannerStore(path).Appointment(source.Id);
                Check(stored.Day==PlannerStore.DayKey(Target) && stored.StartsAt=="09:30" && stored.EndsAt=="10:30","new date and original times survive restart");
                Check(!grid.MoveEntry(source,Target.AddDays(1)) && db.Appointment(source.Id).Day==stored.Day,"an old drag cannot move the appointment a second time");
                db.Undo();
                Check(db.Appointment(source.Id).Day==PlannerStore.DayKey(SourceDay),"one undo restores the original date");
                grid.SetDate(Target,true);
                size=prefs.Size.Copy();
                size.Audience=CalendarAudience.Life;
                prefs.Apply(size);
                WindowProbe.Idle();
                var personal=grid.EntriesOn(Target).Single(e=>e.Id=="private");
                data=Arm(grid,personal);
                Route(Cell(grid,SourceDay),data,DragDrop.PreviewDragOverEvent);
                Check(footer.Text.Contains("10:00–10:30") && !footer.Text.Contains("고객") && !AutomationProperties.GetItemStatus(Cell(grid,SourceDay)).Contains("고객"),"life view sees the occupied time without the work title");
                size=prefs.Size.Copy();
                size.Audience=CalendarAudience.Work;
                prefs.Apply(size);
                WindowProbe.Idle();
                Check(Route(Cell(grid,SourceDay),data,DragDrop.PreviewDragOverEvent).Effects==DragDropEffects.None && !grid.MoveEntry(personal,SourceDay),"changing audience during a drag cannot move the hidden source");
                var occurrence=earlier.AddDays(7);
                var item=db.EventsBetween(occurrence,occurrence).Single(e=>e.Id.StartsWith("weekly@"));
                var next=item.Start.AddDays(7).Date;
                var note=db.SaveMinutes(item,db.Meeting(item),"도면 검토","R02 확정","도면 전달");
                var action=db.AddMeetingAction(note,"가상 후속 확인",Target.AddDays(2));
                data=Arm(grid,item);
                Route(Cell(grid,next),data,DragDrop.PreviewDragOverEvent);
                Check(footer.Text.Contains("이번 회차") && footer.Text.Contains("겹침 15:00–16:00"),"a different occurrence of the same series still reserves its time");
                var movedTo=Target.AddDays(1);
                var dest=Cell(grid,movedTo);
                Check(Route(dest,data,DragDrop.PreviewDropEvent).Effects==DragDropEffects.Move,"one drag moves just the selected repeating meeting");
                var reopened=new PlannerStore(path);
                var detached=reopened.EventsBetween(movedTo,movedTo).Single(e=>e.Title==repeat.Title);
                Check(detached.Id!=item.Id && !detached.Id.Contains("@") && reopened.Appointment(detached.Id).Repeat==null && !reopened.EventsBetween(occurrence,occurrence).Any(e=>e.Id==item.Id)
                    && reopened.EventsBetween(earlier,earlier).Any(e=>e.Id==RecurringPlan.OccurrenceId(repeat.Id,earlier)) && reopened.EventsBetween(next,next).Any(e=>e.Id==RecurringPlan.OccurrenceId(repeat.Id,next)),"previous and future instances keep their dates and the moved occurrence has one new identity");
                var linked=reopened.Meeting(detached);
                Check(linked.Day==PlannerStore.DayKey(movedTo) && linked.Decisions=="R02 확정" && linked.ActionIds.Contains(action.Id) && !reopened.Meetings.Any(m=>m.EventId==item.Id),"minutes and follow-up stay on the moved occurrence after reload");
                bool stale=false;
                try{db.SaveMinutes(item,note,"이전 창",note.Decisions,note.NextActions);}catch(PlannerInputException){stale=true;}
                Check(stale && !db.Meetings.Any(m=>m.EventId==item.Id),"an editor open on the old occurrence cannot recreate orphaned minutes");
                db.Undo();
                Check(db.Meeting(item).Decisions=="R02 확정" && db.Meeting(item).ActionIds.Contains(action.Id),"undo reattaches minutes and action to the same occurrence");
                var span=Add(db,"span","이틀 현장 검토",earlier,"18:00","09:00",DesignActivity.Commission);
                span=span.Copy();
                span.EndDay=PlannerStore.DayKey(earlier.AddDays(1));
                span.Repeat=RecurringPlan.Weekly;
                db.Save(span);
                var longItem=db.EventsBetween(occurrence,occurrence).Single(e=>e.Id==RecurringPlan.OccurrenceId("span",occurrence));
                Check(grid.MoveEntry(longItem,Target) && db.EventsBetween(Target,Target).Single(e=>e.Title==span.Title).End==Target.AddDays(1).AddHours(9),"moving a later multi-day occurrence preserves the span from its original series template");
                grid.SetDate(Target,true);
                var allDay=Add(db,"all-day","이틀짜리 가상 메모",Target,null,null,DesignActivity.General);
                allDay=allDay.Copy();
                allDay.EndDay=PlannerStore.DayKey(Target.AddDays(1));
                db.Save(allDay);
                var full=db.EventsBetween(Target,Target).Single(e=>e.Id==allDay.Id);
                data=Arm(grid,full);
                var newDay=Target.AddDays(3);
                var dayCell=Cell(grid,newDay);
                Route(dayCell,data,DragDrop.PreviewDragOverEvent);
                Check(footer.Text.Contains("종일") && footer.Text.Contains("1/8까지") && !footer.Text.Contains("겹치는 일정 없음"),
                    "multi-day all-day note shows its inclusive last date without declaring the day free");
                Route(dayCell,data,DragDrop.PreviewDropEvent);
                Check(db.Appointment(allDay.Id).EndDay=="2027-01-08" && db.Appointment(allDay.Id).StartsAt==null,"all-day move keeps both inclusive dates after saving");
                grid.SetDate(Target,true);
                var last=grid.VisibleLast;
                var beyond=last.AddDays(1);
                Add(db,"after-grid","가상 비공개 다음날",beyond,"01:30","03:00",DesignActivity.Family);
                var overnight=Add(db,"overnight","야간 검토",Target,"23:00","02:00",DesignActivity.CustomerMeeting);
                data=Arm(grid,db.EventsBetween(Target,Target).Single(e=>e.Id==overnight.Id));
                Route(Cell(grid,last),data,DragDrop.PreviewDragOverEvent);
                Check(footer.Text.Contains(beyond.ToString("M/d",System.Globalization.CultureInfo.InvariantCulture)+" 01:30–02:00") && !footer.Text.Contains("비공개"),"final visible cell finds clashes beyond the displayed calendar without revealing the next-day title");
                win.Width=840;
                WindowProbe.Idle();
                Route(Cell(grid,last),data,DragDrop.PreviewDragOverEvent);
                Check(WindowProbe.InClientArea(win,footer) && footer.Text.Contains("01:30–02:00"),"narrow desktop retains exact destination and times in the footer");
                win.Width=1210;
                typeof(CalendarView).GetField("moving",Instance).SetValue(grid,null);
                var fileData=new DataObject();
                fileData.SetData(DataFormats.FileDrop,new[]{Path.Combine(root,"mock-drawing.txt")});
                var fileCell=Cell(grid,Target);
                Check(Route(fileCell,fileData,DragDrop.PreviewDragOverEvent,DragDropEffects.Copy).Effects==DragDropEffects.Copy && Field<DispatcherTimer>(grid,"dragHold").IsEnabled && footer.Text.Contains("사본"),"external Explorer files retain the copy preview and dwell timer");
                archive.LinkImports=true;
                Check(Route(Cell(grid,Target.AddDays(1)),fileData,DragDrop.PreviewDragOverEvent,DragDropEffects.Link).Effects==DragDropEffects.Link && footer.Text.Contains("바로가기"),"external links retain the archive destination label");
                typeof(CalendarView).GetField("movingTask",Instance).SetValue(grid,"todo");
                var taskData=new DataObject();
                taskData.SetData(Format,"todo");
                Route(Cell(grid,Target.AddDays(2)),taskData,DragDrop.PreviewDragOverEvent);
                Check(footer.Text.Contains("작업일 지정") && !footer.Text.Contains("겹침"),"assigning a task keeps its own caption");
            }
            finally { win.Close(); }
        }
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            var root=Directory.CreateDirectory(Path.Combine(args[0],"calendar-drag")).FullName;
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Intervals();
            Workflow(root,app);
            app.Shutdown();
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
