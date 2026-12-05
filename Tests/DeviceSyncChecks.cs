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
using CtrlDesk;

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
    private static IPAddress clientAddress = IPAddress.Loopback;
    private static IPAddress[] networks = { IPAddress.Loopback };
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
        server = new DeviceSyncService(planner,null,dispatcher,configPath,()=>clock,()=>networks);
    }
    private static string StartLink()
    {
        var uri = new Uri(server.NewLink());
        var q = HttpUtility.ParseQueryString(uri.Query);
        port = Int32.Parse(q["port"],CultureInfo.InvariantCulture);
        pin=q["pin"];
        clientAddress=IPAddress.Parse(q["host"]);
        Check(pin.Length == 64 && q["code"].Length >= 40 && uri.Host == "pair","pairing URL shape");
        return q["code"];
    }
    private static Response Call(string method,string path,object json=null,string token=null,string otherPin=null)
    {
        using (var client=new TcpClient())
        {
            client.Connect(clientAddress,port);
            client.ReceiveTimeout=6000;
            client.SendTimeout=6000;
            using (var tls=new SslStream(client.GetStream(),false,(s,cert,chain,errors)=>
                cert!=null && DeviceSecrets.Equal(DeviceSecrets.Hash(cert.GetRawCertData()),otherPin??pin)))
            {
                tls.AuthenticateAsClient("localhost",null,SslProtocols.Tls12,false);
                byte[] body = json == null ? new byte[0] : Encoding.UTF8.GetBytes(CloudJson.Write(json));
                var head = method+" "+path+" HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n"+
                    (body.Length==0 ? "" : "Content-Type: application/json\r\nContent-Length: "+body.Length+"\r\n")+
                    (token==null ? "" : "Authorization: Bearer "+token+"\r\n")+"\r\n";
                var header=Encoding.ASCII.GetBytes(head);
                tls.Write(header,0,header.Length);
                if (body.Length>0) tls.Write(body,0,body.Length);
                tls.Flush();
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

    private static bool Refuses(IPAddress address,int wantedPort)
    {
        using(var c=new TcpClient())
        {
            try { c.Connect(address,wantedPort); return false; }
            catch(SocketException e) { return e.SocketErrorCode == SocketError.ConnectionRefused; }
        }
    }

    private static Button NamedButton(Window window,string name)
    {
        return WindowProbe.All<Button>(window).Single(b=>b.IsVisible && Equals(b.Content,name));
    }

    private static void ReconnectChecks(string a,string b)
    {
        const string device="/v1/device", queue="/v1/handoffs";
        var first=IPAddress.Loopback;
        var second=IPAddress.Parse("127.0.0.2");
        var publicAddress=IPAddress.Parse("203.0.113.40");
        var oldPort=port;
        var expectedPin=pin;
        var peers=Ui(()=>server.Peers());
        var aId=peers[0].Id;
        var bId=peers[1].Id;
        var createdAt=clock;
        var inbound=new { id=Guid.NewGuid().ToString("D"),text="합성 출장 메모" };
        Ui(delegate {
            networks=new[]{first,first,second,publicAddress,IPAddress.Any,IPAddress.IPv6Any,IPAddress.Parse("169.254.10.10")};
            server.RefreshNetwork();
            Check(server.Addresses().SequenceEqual(new[]{first,second}),"only explicit test loopbacks and private network candidates");
            Check(DeviceSyncService.PrivateAddress(IPAddress.Parse("172.16.0.1")) && DeviceSyncService.PrivateAddress(IPAddress.Parse("172.31.255.255")) &&
                !DeviceSyncService.PrivateAddress(IPAddress.Parse("172.15.255.254")) && !DeviceSyncService.PrivateAddress(IPAddress.Parse("172.32.0.1")) &&
                !DeviceSyncService.PrivateAddress(IPAddress.Loopback),"production address choices require RFC1918 IPv4");
            foreach (var rejected in new[]{publicAddress,IPAddress.Any,IPAddress.Parse("10.91.24.87")})
            {
                bool refused=false;
                try { server.Enable(rejected,oldPort); } catch(ArgumentException) { refused=true; }
                Check(refused && server.Host==first.ToString(),"foreign, wildcard and unassigned addresses cannot take the listener");
            }
            server.SendText(aId,"A에게 전달"); server.SendText(bId,"B에게 전달");
        });
        var ar=Call("GET",queue,null,a).Rows("items").Single();
        var br=Call("GET",queue,null,b).Rows("items").Single();
        Check(Call("POST",queue,inbound,a).Status==200,"capture a pending inbound message before Wi-Fi changes");
        var cleared=new {id=Guid.NewGuid().ToString("D"),text="승인한 합성 메모"};
        Check(Call("POST",queue,cleared,a).Status==200,"capture a second receipt before switching");
        Ui(()=>server.DismissText(aId,cleared.id));
        var response=Call("GET",device,null,a);
        Check(response.Status==200 && response.Json.Count==1 && (int)response.Json["version"]==1 &&
            Call("GET",device,null,b).Status==200 && Call("GET",device).Status==401 && Call("GET",device,null,new string('0',43)).Status==401,
            "identity probe authenticates both registered peers and discloses only protocol version");
        var initialUrl=Ui(()=>server.ReconnectLink());
        Check(initialUrl!=null && !Ui(()=>server.PairAvailable),"viewing the reconnect URI issues no registration grant");
        var grant=Ui(()=>StartLink());
        var saved=File.ReadAllBytes(configPath);
        Ui(delegate {
            var occupied=new TcpListener(second,0);
            occupied.ExclusiveAddressUse=true; occupied.Start();
            bool busy=false;
            try { server.Enable(second,((IPEndPoint)occupied.LocalEndpoint).Port); } catch (SocketException) { busy=true; }
            finally { occupied.Stop(); }
            Check(busy && server.Enabled && server.IsPairLink(initialUrl.Replace("://reconnect?","://pair?")+"&code="+grant) && server.Host==first.ToString() &&
                File.ReadAllBytes(configPath).SequenceEqual(saved),"occupied candidate leaves active endpoint, grant and protected state intact");
            bool denied=false;
            using(File.Open(configPath,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                try { server.Enable(second,oldPort); } catch(IOException) { denied=true; } catch(UnauthorizedAccessException) { denied=true; }
            }
            Check(denied && server.Host==first.ToString() && server.PairAvailable && File.ReadAllBytes(configPath).SequenceEqual(saved),
                "protected store write failure rolls back migration and preserves the original grant");
        });
        Check(Call("GET",device,null,a).Status==200 && Refuses(second,oldPort),"rollback keeps authenticated original and closes staged listener");

        // The OS socket itself still works on loopback. The injected interface list alone loses the selected address.
        Ui(delegate {
            networks=new[]{second}; server.RefreshNetwork();
            Check(!server.Enabled && server.Requested && server.Host==first.ToString() && server.Problem!=null &&
                !server.PairAvailable && server.ReconnectLink()==null && server.Peers().Length==2,"missing active IP closes listener, revokes grant and preserves opt-in and device identities");
        });
        Check(Refuses(first,oldPort) && Refuses(second,oldPort),"lost IP never falls back to another available interface");
        Ui(delegate {
            networks=new[]{first,second}; server.RefreshNetwork();
            Check(server.Enabled && server.Host==first.ToString() && server.Problem==null,"return of selected IP restores saved listener without new registration");
        });
        Check(Call("GET",device,null,a).Status==200 && Call("GET",device,null,b).Status==200 &&
            Call("POST","/v1/pair",new {code=grant,name="사용한 주소"}).Status==403,
            "returning address accepts existing bearers while the old grant stays invalid");

        var abandoned=Ui(()=>StartLink());
        Ui(delegate {
            networks=new[]{second}; server.RefreshNetwork(); server.Dispose(); Make();
            Check(!server.Enabled && server.Requested && server.Peers().Select(p=>p.Id).SequenceEqual(new[]{aId,bId}),
                "restart on another network retains registrations while waiting for the selected address");
        });
        string shown=null;
        Ui(delegate {
            using(var settings=new AppearanceWindow(new DesktopPreferences(Path.Combine(folder,"fixture-layout.json")),delegate {},null,null,null,null,server))
            {
                WindowProbe.Isolate(settings); settings.OpenDevices(); WindowProbe.Idle();
                var panel=WindowProbe.All<DeviceSyncPanel>(settings).Single();
                panel.CopyText=s=>shown=s; // Exercise the copy button without reading or changing the user's clipboard.
                var select=WindowProbe.Named<ComboBox>(settings,"연결할 PC 주소");
                Check(select.SelectedItem==null && !NamedButton(settings,"선택한 주소 적용").IsEnabled &&
                    !WindowProbe.All<Button>(settings).Any(x=>Equals(x.Content,"새 기기 등록")),
                    "real WPF settings wait for an explicit choice and do not suggest re-registering offline");
                WindowProbe.Snap(settings,folder,"reconnect-waiting");
                select.SelectedItem=second;
                Check(NamedButton(settings,"선택한 주소 적용").IsEnabled,"choosing the new address enables Apply");
                WindowProbe.Click(settings,"선택한 주소 적용");
                WindowProbe.Click(settings,"주소 갱신 링크 복사");
                Check(WindowProbe.All<Image>(panel).Any(i=>i.IsVisible && i.Source!=null && i.Source.Width>=160) &&
                    NamedButton(settings,"기존 기기 주소 갱신").IsEnabled && NamedButton(settings,"새 기기 등록").IsEnabled,
                    "applied address shows a real QR, copy action and distinct existing and new device commands");
                WindowProbe.Snap(settings,folder,"reconnect-existing-device");
                WindowProbe.Click(settings,"새 기기 등록");
                Check(server.PairAvailable && NamedButton(settings,"등록 링크 복사").IsEnabled &&
                    !WindowProbe.All<Button>(panel).Any(i=>Equals(i.Content,"주소 갱신 링크 복사")),"new-device controls produce a single registration grant");
                WindowProbe.Click(settings,"기존 기기 주소 갱신"); WindowProbe.Click(settings,"주소 갱신 링크 복사");
                Check(!server.PairAvailable,"returning to existing-device mode cancels the registration grant");
            }
        });
        var uri=new Uri(shown);
        var query=HttpUtility.ParseQueryString(uri.Query);
        Check(uri.Scheme=="ctrldesk" && uri.Host=="reconnect" && query.Count==3 && query["host"]==second.ToString() &&
            query["port"]==oldPort.ToString(CultureInfo.InvariantCulture) && query["pin"]==expectedPin &&
            query["code"]==null && query["token"]==null,"copied reconnect QR endpoint has only new host, port and original DER fingerprint");
        Check(Refuses(first,oldPort),"old address stays closed after the explicit move");
        clientAddress=second;
        Check(Call("GET",device,null,a).Status==200 && Call("GET",device,null,b).Status==200 &&
            Call("POST","/v1/pair",new {code=abandoned,name="구 주소 코드"}).Status==403,"original credentials work on new pinned PC without another registration");
        ThrowsWrongPin();
        Ui(delegate {
            networks=new[]{second,first}; server.RefreshNetwork(); server.Dispose(); Make();
            Check(server.Enabled && server.Host==second.ToString() && server.Peers().Select(p=>p.Id).SequenceEqual(new[]{aId,bId}),
                "new address and both stable peer IDs survive restart even if previous IP returns");
        });
        var nextA=Call("GET",queue,null,a).Rows("items").Single();
        var nextB=Call("GET",queue,null,b).Rows("items").Single();
        Check((string)nextA["id"]==(string)ar["id"] && (string)nextA["text"]=="A에게 전달" &&
            (string)nextB["id"]==(string)br["id"] && (string)nextB["text"]=="B에게 전달","outbound messages preserve identity and recipient across address change and restart");
        Check(Call("POST",queue,inbound,a).Status==200 && Call("POST",queue,cleared,a).Status==200 &&
            Ui(()=>server.Inbox().Single().Id)==inbound.id,"unacknowledged retry and previously dismissed retry are never duplicated");
        Ui(()=>server.DismissText(aId,inbound.id));
        Check(Call("DELETE",queue+"/"+(string)ar["id"],null,b).Status==200 && Call("GET",queue,null,a).Rows("items").Length==1,
            "one peer still cannot acknowledge another peer's queue after reconnect");
        Check(Call("DELETE",queue+"/"+(string)ar["id"],null,a).Status==200,"recipient confirms its existing handoff after migration");
        Ui(delegate { clock=createdAt.AddHours(24).AddSeconds(-1); });
        Check(Call("GET",queue,null,b).Rows("items").Length==1,"moving the IP does not shorten the original 24-hour retention");
        Ui(delegate { clock=createdAt.AddHours(24); });
        Check(Call("GET",queue,null,b).Rows("items").Length==0,"moving the IP does not restart the original 24-hour retention");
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
        ReconnectChecks(a,b);
        Check(Call("GET","/v1/agenda?from=2026-11-01&to=2027-01-02",null,a).Status==400,"62 days enforced");
        Check(Call("GET","/v1/agenda?from=2026-02-30&to=2026-03-02",null,a).Status==400,"strict dates");
        var agenda=Call("GET",range,null,a);
        Check(agenda.Status==200 && !agenda.Text.Contains("SECRET") && !agenda.Text.Contains("synthetic-"),"redacted snapshot");
        var meeting=agenda.Rows("events").Single();
        var task=agenda.Rows("tasks").Single();
        Check((string)agenda.Json["zone"]==DeviceSyncData.ZoneName(TimeZoneInfo.Local) &&
            DeviceSyncData.ZoneName(TimeZoneInfo.FindSystemTimeZoneById("Korea Standard Time"))=="Asia/Seoul" &&
            DeviceSyncData.ZoneName(TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time"))=="Asia/Bangkok","agenda names the PC zone");
        string movedDay="2026-12-03", movedStart="23:30";
        DeviceSyncData.FromDeviceClock("Asia/Ho_Chi_Minh",TimeZoneInfo.FindSystemTimeZoneById("Korea Standard Time"),ref movedDay,ref movedStart);
        Check(movedDay=="2026-12-04" && movedStart=="01:30","a Bac Ninh 23:30 entry lands at 01:30 next day on a Seoul PC");
        Check((string)meeting["kind"]=="meeting" && (string)meeting["day"]=="2026-12-02" && (string)meeting["endDay"]==day && (string)meeting["end"]=="10:00","carry-in meeting");
        var taskUrl="/v1/tasks/"+(string)task["id"];
        var stamp=(string)task["stamp"];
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
        Check(Call("GET","/v1/device",null,a).Status==401 && Call("GET","/v1/handoffs",null,a).Status==401 &&
            Call("GET","/v1/device",null,b).Status==200 && Ui(()=>server.Peers().Length)==1,
            "revoked device cannot recover a session with an address link while second device remains authenticated");
        Ui(delegate { server.Disable(); server.Dispose(); Make(); Check(!server.Enabled && server.Peers().Length==1,"persistent opt-out");});
    }

    // Loopback-only synthetic fixture for a companion emulator. The output file contains a short-lived test pairing link.
    private static int ServeFixture(string[] args)
    {
        if (args.Length<3 || !Path.IsPathRooted(args[1]) || !Path.IsPathRooted(args[2]) || Directory.Exists(args[1]) || File.Exists(args[2]))
            throw new ArgumentException("Pass a new absolute synthetic folder and a new absolute pairing-link file.");
        folder=args[1];
        Directory.CreateDirectory(folder);
        planPath=Path.Combine(folder,"planner.json");
        configPath=Path.Combine(folder,"devices.dat");
        planner=new PlannerStore(planPath);
        Seed(PlannerStore.DayKey(DateTime.Today));
        using(server=new DeviceSyncService(planner,null,dispatcher,configPath,null,()=>new[]{ IPAddress.Loopback }))
        {
            server.Enable(IPAddress.Loopback,0);
            var link=server.NewLink();
            PublishFixtureFile(args[2],link);
            var sent=new HashSet<string>();
            string firstPeer=null;
            Action snapshot=delegate {
                var peers=server.Peers();
                foreach(var p in peers)
                {
                    if(firstPeer==null) firstPeer=p.Id;
                    if(sent.Add(p.Id)) server.SendText(p.Id,"합성 회의 메모 · ECO 검토");
                }
                PublishFixtureFile(Path.Combine(folder,"peer-count.txt"),peers.Length.ToString(CultureInfo.InvariantCulture));
                PublishFixtureFile(Path.Combine(folder,"inbox-count.txt"),server.Inbox().Length.ToString(CultureInfo.InvariantCulture));
            };
            server.Changed+=delegate {snapshot();};
            snapshot();
            var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1)};
            var deadline=DateTime.UtcNow.AddMinutes(12);
            timer.Tick+=delegate {
                var nextPair=Path.Combine(folder,"next-pair.txt");
                if (ConsumeFixtureCommand("new-pair"))
                {
                    if (File.Exists(args[2])) File.Delete(args[2]);
                    PublishFixtureFile(nextPair,server.NewLink());
                }
                if (ConsumeFixtureCommand("change-address"))
                {
                    // Android emulator's 10.0.2.2 is the host loopback, so no LAN interface is ever opened here.
                    server.Enable(IPAddress.Loopback,0);
                    PublishFixtureFile(Path.Combine(folder,"reconnect-uri.txt"),
                        server.ReconnectLink().Replace("host=127.0.0.1&","host=10.0.2.2&"));
                }
                if (ConsumeFixtureCommand("revoke-first") && firstPeer!=null)
                {
                    server.RemovePeer(firstPeer);
                    snapshot();
                    PublishFixtureFile(Path.Combine(folder,"revoked"),"1");
                }
                if(!server.PairAvailable)
                {
                    if(File.Exists(args[2])) File.Delete(args[2]);
                    if(File.Exists(nextPair)) File.Delete(nextPair);
                }
                if(DateTime.UtcNow>=deadline || File.Exists(Path.Combine(folder,"stop"))) { timer.Stop(); dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal); }
            };
            timer.Start();
            try {Dispatcher.Run();}
            finally
            {
                if(File.Exists(args[2])) File.Delete(args[2]);
                var nextPair=Path.Combine(folder,"next-pair.txt");
                if(File.Exists(nextPair)) File.Delete(nextPair);
            }
        }
        return 0;
    }

    private static void PublishFixtureFile(string file,string value)
    {
        var staged=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(staged,value,new UTF8Encoding(false));
            if(File.Exists(file)) File.Replace(staged,file,null);
            else File.Move(staged,file);
        }
        finally { if(File.Exists(staged)) File.Delete(staged); }
    }

    private static bool ConsumeFixtureCommand(string name)
    {
        var file=Path.Combine(folder,name);
        if(!File.Exists(file)) return false;
        File.Delete(file);
        return true;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        CalendarLibraries.Load();
        dispatcher=Dispatcher.CurrentDispatcher;
        if (args.Length>0 && args[0]=="serve") return ServeFixture(args);
        folder=Path.Combine(args[0],"device-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        planPath=Path.Combine(folder,"planner.json");
        configPath=Path.Combine(folder,"devices.dat");
        Exception error=null;
        Task.Run(delegate {
            try { Run(); }
            catch(Exception ex) { error=ex; }
            finally { Ui(delegate {if(server!=null)server.Dispose();dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);}); }
        });
        Dispatcher.Run();
        if(error!=null) {Console.Error.WriteLine(error);return 1;}
        Console.WriteLine(assertions+" device sync assertions passed (two real loopback addresses, pinned TLS, DPAPI rollback, two recipients, WPF reconnect).");
        return 0;
    }
}
