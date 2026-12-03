using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WorkCalendar;

internal static class DeviceSyncChecks
{
    private sealed class Response
    {
        internal int Status;
        internal string Text;
        internal Dictionary<string,object> Json;
        internal Dictionary<string,object>[] Rows(string key)
        {
            return ((System.Collections.IEnumerable)Json[key]).Cast<Dictionary<string,object>>().ToArray();
        }
    }
    private static Dispatcher dispatcher;
    private static DeviceSyncService server;
    private static PlannerStore planner;
    private static string folder, planPath, configPath;
    private static string pin;
    private static int port;
    private static DateTime clock = DateTime.UtcNow;
    private static int assertions;
    private static void Check(bool value,string label)
    { if (!value) throw new InvalidOperationException("FAILED: " + label); assertions++; }
    private static void Ui(Action action) { dispatcher.Invoke(action); }
    private static T Ui<T>(Func<T> action) { return dispatcher.Invoke(action); }
    private static void Make()
    {
        planner = new PlannerStore(planPath);
        server = new DeviceSyncService(planner,null,dispatcher,configPath,()=>clock);
    }
    private static string StartLink()
    {
        var uri = new Uri(server.NewLink());
        var q = HttpUtility.ParseQueryString(uri.Query);
        port = Int32.Parse(q["port"],CultureInfo.InvariantCulture); pin=q["pin"];
        Check(pin.Length == 64 && q["code"].Length >= 40 && uri.Host == "pair","pairing URL shape");
        return q["code"];
    }
    private static Response Call(string method,string path,object json=null,string token=null,string otherPin=null)
    {
        using (var client=new TcpClient())
        {
            client.Connect(IPAddress.Loopback,port);
            client.ReceiveTimeout=6000; client.SendTimeout=6000;
            using (var tls=new SslStream(client.GetStream(),false,(s,cert,chain,errors)=>
                cert!=null && DeviceSecrets.Equal(DeviceSecrets.Hash(cert.GetRawCertData()),otherPin??pin)))
            {
                tls.AuthenticateAsClient("localhost",null,SslProtocols.Tls12,false);
                byte[] body = json == null ? new byte[0] : Encoding.UTF8.GetBytes(CloudJson.Write(json));
                var head = method+" "+path+" HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n"+
                    (body.Length==0 ? "" : "Content-Type: application/json\r\nContent-Length: "+body.Length+"\r\n")+
                    (token==null ? "" : "Authorization: Bearer "+token+"\r\n")+"\r\n";
                var header=Encoding.ASCII.GetBytes(head); tls.Write(header,0,header.Length);
                if (body.Length>0) tls.Write(body,0,body.Length); tls.Flush();
                using (var reader=new StreamReader(tls,new UTF8Encoding(false,true)))
                {
                    var status=Int32.Parse(reader.ReadLine().Split(' ')[1],CultureInfo.InvariantCulture);
                    string row;
                    do { row=reader.ReadLine(); if (row==null) throw new EndOfStreamException(); } while (row!="");
                    var text=reader.ReadToEnd();
                    return new Response { Status=status,Text=text,Json=CloudJson.Read<Dictionary<string,object>>(text) };
                }
            }
        }
    }
    private static void ThrowsWrongPin()
    {
        bool rejected=false;
        try { Call("GET","/v1/agenda",null,null,new string('0',64)); }
        catch (AuthenticationException) { rejected=true; }
        Check(rejected,"real peer certificate pin mismatch");
    }
    private static string Register(string code,string name)
    {
        var result=Call("POST","/v1/pair",new {code=code,name=name});
        Check(result.Status==200 && ((string)result.Json["token"]).Length==43,"one-time pairing");
        return (string)result.Json["token"];
    }
    private static void Seed(string day)
    {
        var date = PlannerStore.ParseDay(day);
        planner.Save(new PlannerAppointment { Id="synthetic-event", Day=PlannerStore.DayKey(date.AddDays(-1)), EndDay=day,
            Title="ECO 설계 회의", StartsAt="23:00", EndsAt="10:00", Category=WorkCategory.Meeting,
            Notes="SECRET-MINUTES", Place="SECRET-LOCATION", Activity=DesignActivity.General });
        planner.Save(new PlannerAppointment { Id="synthetic-family",Day=day,Title="SECRET-FAMILY",Activity=DesignActivity.Family });
        planner.Save(new PlannerAppointment { Id="synthetic-private",Day=day,Title="SECRET-PRIVATE",SourcePrivate=true });
        planner.Save(new PlannerAppointment { Id="synthetic-note",Day=day,Title="SECRET-NOTE",Category=WorkCategory.Note });
        planner.Save(new PlannerTask { Id="synthetic-task", DueDay=day, Title="시험 도면 검토",Activity=DesignActivity.General,Notes="SECRET-DRAWING"});
        planner.Save(new PlannerTask { Id="synthetic-personal", DueDay=day, Title="SECRET-PERSONAL-TASK",Activity=DesignActivity.Social});
    }

    private static Window OpenMinutesComposer(ProjectDesk desk,string selected)
    {
        var ready = new TaskCompletionSource<Window>();
        dispatcher.BeginInvoke(new Action(delegate {
            try
            {
                var decision = WindowProbe.Named<TextBox>(desk,"결정 사항");
                decision.Focus();
                decision.Select(decision.Text.IndexOf(selected,StringComparison.Ordinal), selected.Length);
                var share = WindowProbe.All<Button>(desk).Single(button => Equals(button.Content,"선택한 글 보내기"));
                if (!share.IsEnabled) throw new InvalidOperationException("Meeting selection did not enable device sharing.");
                // ShowDialog starts a nested WPF dispatcher. The worker can make real TLS requests while the preview is open.
                dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
                    try
                    {
                        var dialog = desk.OwnedWindows.Cast<Window>().Single(w => w.Title == "내 기기로 보내기" && w.IsVisible);
                        WindowProbe.Isolate(dialog);
                        ready.TrySetResult(dialog);
                    }
                    catch (Exception e) { ready.TrySetException(e); }
                }));
                share.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!ready.Task.IsCompleted) ready.TrySetException(new InvalidOperationException("Share closed without showing a preview."));
            }
            catch (Exception e) { ready.TrySetException(e); }
        }));
        if (!ready.Task.Wait(TimeSpan.FromSeconds(8))) throw new TimeoutException("Timed out opening the synthetic meeting handoff preview.");
        return ready.Task.Result;
    }

    private static void SelectedMeetingHandoff(string firstToken,string secondToken)
    {
        const string agenda = "공유 범위 밖의 회의 안건";
        const string selected = "R03 승인";
        const string decisions = "사전 논의 내용 / R03 승인 / 나머지 결정 사항";
        const string actions = "다른 후속 할 일";
        const string queue = "/v1/handoffs";
        var savedService = Ui(() => DeviceSyncService.Current);
        ProjectDesk desk = null;
        CloudLibrary localCloud = null;
        CalendarEntry meeting = null;
        try
        {
            Ui(delegate {
                DeviceSyncService.Current = server;
                localCloud = new CloudLibrary(dispatcher,Path.Combine(folder,"synthetic-calendar-services"));
                desk = new ProjectDesk(planner, localCloud, new FolderArchive(Path.Combine(folder,"synthetic-archive")), null,d => {});
                WindowProbe.Isolate(desk);
                var day = new DateTime(2026,12,3);
                meeting = planner.EventsBetween(day,day).Single(e => e.Id == "synthetic-event");
                desk.Open("회의록",day,meeting.Id); WindowProbe.Idle();
                WindowProbe.Named<TextBox>(desk,"안건").Text = agenda;
                WindowProbe.Named<TextBox>(desk,"결정 사항").Text = decisions;
                WindowProbe.Named<TextBox>(desk,"할 일").Text = actions;
            });
            var dialog = OpenMinutesComposer(desk,selected);
            Ui(delegate {
                var destination = WindowProbe.All<ComboBox>(dialog).Single();
                Check(destination.Items.Cast<DevicePeer>().Select(p=>p.Name).SequenceEqual(new[]{"테스트 Android","테스트 iPad"}) &&
                    ((DevicePeer)destination.SelectedItem).Name == "테스트 Android","real composer displays the two registered recipients");
                Check(WindowProbe.All<TextBox>(dialog).Single().Text == selected && dialog.Owner == desk,
                    "real meeting selection opens a preview containing only the selected characters");
                destination.SelectedIndex=1;
            });
            Check(Call("GET",queue,null,firstToken).Rows("items").Length == 0 && Call("GET",queue,null,secondToken).Rows("items").Length == 0,
                "changing recipient while preview is open sends nothing");
            Ui(delegate {dialog.Close(); WindowProbe.Idle();});
            Check(Call("GET",queue,null,firstToken).Rows("items").Length == 0 && Call("GET",queue,null,secondToken).Rows("items").Length == 0,
                "closing the preview cancels delivery to both devices");
            dialog = OpenMinutesComposer(desk,selected);
            Ui(delegate {
                var destination = WindowProbe.All<ComboBox>(dialog).Single();
                destination.SelectedItem = destination.Items.Cast<DevicePeer>().Single(p => p.Name == "테스트 iPad");
                var send = WindowProbe.All<Button>(dialog).Single(b => Equals(b.Content,"보내기"));
                Check(send.IsEnabled && ((DevicePeer)destination.SelectedItem).Name == "테스트 iPad" &&
                    WindowProbe.All<TextBox>(dialog).Single().Text == selected,"second recipient and exact text visibly selected before confirmation");
                var body = WindowProbe.All<TextBox>(dialog).Single();
                Check(body.AcceptsReturn && body.MaxLength == 0 && body.ActualHeight > 80,
                    "meeting handoff has a multi-line preview without the calculator's 256-character input limit");
                body.Text = new string('가',4001);
                Check(!send.IsEnabled && body.Text.Length == 4001, "over-limit text remains visible for editing and is not sent");
                body.Text = new string('가',3998) + "\r\n";
                Check(send.IsEnabled && body.Text.Length == 4000, "a full 4000-character multi-line message can be reviewed and sent");
                body.Text = selected;
                WindowProbe.Snap(dialog,folder,"selected-meeting-text");
                WindowProbe.Click(dialog,"보내기");
                Check(!dialog.IsVisible && desk.IsVisible,"confirmed send returns to the same meeting draft");
            });
            var delivered = Call("GET",queue,null,secondToken);
            var item = delivered.Rows("items").Single();
            Check(delivered.Status == 200 && (string)item["text"] == selected && !delivered.Text.Contains(agenda) && !delivered.Text.Contains(actions) &&
                Call("GET",queue,null,firstToken).Rows("items").Length == 0,"only second pinned TLS client receives selected fragment");
            Ui(delegate {
                var noteBeforeSave = new PlannerStore(planPath).Meeting(meeting);
                Check(WindowProbe.Named<TextBox>(desk,"안건").Text == agenda && WindowProbe.Named<TextBox>(desk,"결정 사항").Text == decisions &&
                    WindowProbe.Named<TextBox>(desk,"할 일").Text == actions && String.IsNullOrEmpty(noteBeforeSave.Decisions),
                    "cancel and send preserve the complete draft without implicitly persisting it");
                WindowProbe.Click(desk,"저장");
                var afterSave = new PlannerStore(planPath).Meeting(meeting);
                Check(afterSave.Agenda == agenda && afterSave.Decisions == decisions && afterSave.NextActions == actions,
                    "normal meeting save retains all original fields after selected-text delivery");
            });
            Check(Call("DELETE",queue+"/"+(string)item["id"],null,secondToken).Status==200 &&
                Call("GET",queue,null,secondToken).Rows("items").Length==0,"recipient acknowledges the actual UI-generated delivery");
        }
        finally
        {
            Ui(delegate {
                if (desk != null)
                {
                    foreach(var owned in desk.OwnedWindows.Cast<Window>().ToArray()) owned.Close();
                    desk.Close();
                }
                if(localCloud!=null)localCloud.Dispose();
                DeviceSyncService.Current = savedService;
            });
        }
    }

    private static void Run()
    {
        const string day="2026-12-03";
        const string range="/v1/agenda?from=2026-12-03&to=2026-12-03";
        Ui(delegate {
            Make();
            Check(!server.Enabled && !File.Exists(configPath),"disabled by default without state");
            Seed(day); server.Enable(IPAddress.Loopback,0);
            // Render the opt-in settings via its real control and decode the actual QR into a BitmapImage.
            var panel=new DeviceSyncPanel(server);
            var button=System.Windows.LogicalTreeHelper.GetChildren(panel).Cast<object>().OfType<StackPanel>().First();
            var actions=button.Children.OfType<WrapPanel>().First();
            actions.Children.OfType<Button>().First().RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            Check(button.Children.OfType<Image>().Single().Source.Width>=174,"real QR image rendered");
        });
        var old=Ui(()=>StartLink());
        ThrowsWrongPin();
        Check(Call("GET",range).Status==401,"bearer required");
        Ui(delegate {clock=clock.AddMinutes(6);});
        Check(Call("POST","/v1/pair",new {code=old,name="old"}).Status==403,"link expiry");
        var firstCode=Ui(()=>StartLink());
        var a=Register(firstCode,"테스트 Android");
        Check(Call("POST","/v1/pair",new {code=firstCode,name="repeat"}).Status==403,"single-use code");
        var b=Register(Ui(()=>StartLink()),"테스트 iPad");
        SelectedMeetingHandoff(a,b);
        Check(Call("GET","/v1/agenda?from=2026-11-01&to=2027-01-02",null,a).Status==400,"62 days enforced");
        Check(Call("GET","/v1/agenda?from=2026-02-30&to=2026-03-02",null,a).Status==400,"strict dates");
        var agenda=Call("GET",range,null,a);
        Check(agenda.Status==200 && !agenda.Text.Contains("SECRET") && !agenda.Text.Contains("synthetic-"),"redacted snapshot");
        var meeting=agenda.Rows("events").Single(); var task=agenda.Rows("tasks").Single();
        Check((string)meeting["kind"]=="meeting" && (string)meeting["day"]=="2026-12-02" && (string)meeting["endDay"]==day && (string)meeting["end"]=="10:00","carry-in meeting");
        var taskUrl="/v1/tasks/"+(string)task["id"]; var stamp=(string)task["stamp"];
        Ui(delegate { planner.RenameTask("synthetic-task","새 도면 검토"); });
        Check(Call("PUT",taskUrl,new {done=true,stamp=stamp},a).Status==409,"stale task update");
        Check(Call("PUT",taskUrl,new {done=false,stamp=stamp},a).Status==200,"task state already desired");
        stamp=(string)Call("GET",range,null,a).Rows("tasks").Single()["stamp"];
        Check(Call("PUT",taskUrl,new {done=true,stamp=stamp},a).Status==200 && Ui(()=>planner.Task("synthetic-task").Done),"task updates planner");
        Ui(delegate { planner.SetDone("synthetic-task",false); });
        Check(Call("PUT",taskUrl,new {done=true,stamp=stamp},a).Status==409,"old stamp after an edit and its reversal");
        var uuid=Guid.NewGuid();
        var capture=new {id=uuid.ToString("D"),day=day,title="실험 회의",start="09:30",kind="event"};
        Check(Call("POST","/v1/entries",capture,a).Status==200,"capture");
        Check(Call("POST","/v1/entries",capture,a).Status==200 && Call("GET",range,null,a).Rows("events").Length==2,"capture retry");
        var taskId=Guid.NewGuid();
        var addTask=new {id=taskId.ToString("D"),day=day,title="현장 점검",start="",kind="task"};
        Check(Call("POST","/v1/entries",addTask,a).Status==200 && Ui(()=>planner.Task("device-"+taskId.ToString("N"))!=null),"mobile task creation");
        var bad=new {id=uuid.ToString("D"),day=day,title="다른 내용",start="09:30",kind="event"};
        Check(Call("POST","/v1/entries",bad,a).Status==409,"different request with same id");
        Check(Call("POST","/v1/entries",new {id=Guid.NewGuid().ToString("D"),day=day,title="제목",start="25:00",kind="event"},a).Status==400,"malformed time");
        var aId=Ui(()=>server.Peers().First(p=>p.Name=="테스트 Android").Id);
        Ui(delegate { server.SendText(aId,"선택한 회의 결정사항만\n1. 검토"); });
        var handoffs=Call("GET","/v1/handoffs",null,a).Rows("items");
        Check(handoffs.Length==1 && (string)handoffs[0]["text"]=="선택한 회의 결정사항만\n1. 검토","explicit Windows handoff");
        string outgoing=(string)handoffs[0]["id"];
        Check(Call("GET","/v1/handoffs",null,b).Rows("items").Length==0 &&
            Call("DELETE","/v1/handoffs/"+outgoing,null,b).Status==200 &&
            Call("GET","/v1/handoffs",null,a).Rows("items").Length==1,"per-recipient isolation");
        Check(Call("DELETE","/v1/handoffs/"+outgoing,null,a).Status==200 &&
            Call("DELETE","/v1/handoffs/"+outgoing,null,a).Status==200 && Call("GET","/v1/handoffs",null,a).Rows("items").Length==0,"delivery acknowledgement");
        string incoming=Guid.NewGuid().ToString("D");
        var note=new {id=incoming,text="선택한 메모\r\nECO"};
        Check(Call("POST","/v1/handoffs",note,a).Status==200 && Ui(()=>server.Inbox().Length)==1,"device to Windows");
        Ui(delegate {server.DismissText(aId,incoming);});
        Check(Call("POST","/v1/handoffs",note,a).Status==200 && Ui(()=>server.Inbox().Length)==0,"dismissed text not redelivered");
        Check(Call("POST","/v1/handoffs",new {id=incoming,text="다른 텍스트"},a).Status==409,"hand-off conflict");
        Check(Call("POST","/v1/handoffs",new {id=Guid.NewGuid().ToString("D"),text=new string('한',4001)},a).Status==400,"handoff maximum");
        Check(Call("POST","/v1/handoffs",new {id=Guid.NewGuid().ToString("D"),text=new string('한',4000)},a).Status==200,"4,000 Korean characters in UTF-8");
        Ui(delegate {server.SendText(aId,"24시간 테스트"); clock=clock.AddHours(25);});
        Check(Call("GET","/v1/handoffs",null,a).Rows("items").Length==0,"24 hour expiry");
        Ui(delegate {
            planner.DeleteAppointment("device-"+uuid.ToString("N"));
            server.Dispose(); Make();
            Check(server.Enabled && server.Peers().Length==2,"opt-in and registrations survive restart");
        });
        Check(Call("GET",range,null,a).Status==200,"pin and bearer survive restart");
        Check(Call("POST","/v1/entries",capture,a).Status==200 && Call("GET",range,null,a).Rows("events").Length==1,"receipt survives delete and restart");
        Check(Call("POST","/v1/entries",bad,a).Status==409,"receipt conflicts after restart");
        var tokenDump = Encoding.UTF8.GetString(File.ReadAllBytes(configPath));
        Check(!tokenDump.Contains(a) && !tokenDump.Contains("테스트 Android") && !tokenDump.Contains("선택한"),"protected configuration only");
        Ui(delegate {server.SendText(aId,"해제 테스트");server.RemovePeer(aId);});
        Check(Call("GET",range,null,a).Status==401 && Call("GET",range,null,b).Status==200,"revoke only selected device");
        Ui(delegate { server.Disable(); server.Dispose(); Make(); Check(!server.Enabled && server.Peers().Length==1,"persistent opt-out");});
    }

    // Loopback-only synthetic fixture for a companion emulator. The output file contains a short-lived test pairing link.
    private static int ServeFixture(string[] args)
    {
        if (args.Length<3 || !Path.IsPathRooted(args[1]) || !Path.IsPathRooted(args[2]) || Directory.Exists(args[1]) || File.Exists(args[2]))
            throw new ArgumentException("Pass a new absolute synthetic folder and a new absolute pairing-link file.");
        folder=args[1]; Directory.CreateDirectory(folder);
        planPath=Path.Combine(folder,"planner.json"); configPath=Path.Combine(folder,"devices.dat");
        planner=new PlannerStore(planPath); Seed(PlannerStore.DayKey(DateTime.Today));
        using(server=new DeviceSyncService(planner,null,dispatcher,configPath))
        {
            server.Enable(IPAddress.Loopback,0);
            var link=server.NewLink();
            File.WriteAllText(args[2],link,new UTF8Encoding(false));
            var sent=new HashSet<string>();
            server.Changed+=delegate {
                foreach(var p in server.Peers()) if(sent.Add(p.Id)) server.SendText(p.Id,"합성 회의 메모 · ECO 검토");
                if(server.Inbox().Length>0) File.WriteAllText(Path.Combine(folder,"inbox-count.txt"),server.Inbox().Length.ToString(CultureInfo.InvariantCulture));
            };
            var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
            var deadline=DateTime.UtcNow.AddMinutes(12);
            timer.Tick+=delegate {
                if(!server.PairAvailable && File.Exists(args[2])) File.Delete(args[2]);
                if(DateTime.UtcNow>=deadline || File.Exists(Path.Combine(folder,"stop"))) { timer.Stop(); dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal); }
            };
            timer.Start();
            try {Dispatcher.Run();}
            finally {if(File.Exists(args[2]))File.Delete(args[2]);}
        }
        return 0;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        CalendarLibraries.Load(); dispatcher=Dispatcher.CurrentDispatcher;
        if (args.Length>0 && args[0]=="serve") return ServeFixture(args);
        folder=Path.Combine(args[0],"device-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        planPath=Path.Combine(folder,"planner.json"); configPath=Path.Combine(folder,"devices.dat");
        Exception error=null;
        Task.Run(delegate {
            try { Run(); }
            catch(Exception ex) { error=ex; }
            finally { Ui(delegate {if(server!=null)server.Dispose();dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);}); }
        });
        Dispatcher.Run();
        if(error!=null) {Console.Error.WriteLine(error);return 1;}
        Console.WriteLine(assertions+" device sync assertions passed (pinned TLS loopback, DPAPI, planner, two recipients, WPF QR)."); return 0;
    }
}
