using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CtrlDesk;

internal static class CalendarKeysChecks
{
    private static readonly DateTime Last = new DateTime(2026, 12, 31);
    private static readonly DateTime First = Last.AddDays(1);
    private static void Check(bool ok,string name)
    { if (!ok) throw new InvalidOperationException(name); Console.WriteLine("PASS " + name); }

    private static void KeyAt(UIElement target, Key key)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, key);
        e.RoutedEvent = Keyboard.PreviewKeyDownEvent;
        target.RaiseEvent(e);
        if (!e.Handled) { e.RoutedEvent = Keyboard.KeyDownEvent; target.RaiseEvent(e); }
        WindowProbe.Idle();
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    private static void NativeKey(IntPtr target, int virtualKey)
    {
        if (target==IntPtr.Zero || NativeMethods.GetFocus()!=target) throw new InvalidOperationException("test control has no Win32 focus");
        if (!PostMessage(target,0x0100,new IntPtr(virtualKey),new IntPtr(1)) ||
            !PostMessage(target,0x0101,new IntPtr(virtualKey),new IntPtr(unchecked((int)0xc0000001))))
            throw new InvalidOperationException("test keystroke delivery failed");
        WindowProbe.Idle();
    }

    private sealed class Hangul : TextComposition
    {
        internal Hangul(TextBox field) : base(InputManager.Current,field,"",TextCompositionAutoComplete.Off) { CompositionText="ㅎ"; }
        internal void Update(string text) { CompositionText=text; TextCompositionManager.UpdateComposition(this); }
        internal void Commit(string text) { CompositionText=""; Text=text; TextCompositionManager.CompleteComposition(this); }
    }

    private sealed class GridTest : IDisposable
    {
        internal readonly CalendarView Calendar;
        internal readonly PlannerStore Planner;
        internal readonly DesktopPreferences Settings;
        internal readonly Window Window;
        internal readonly HwndSource Native;
        internal readonly string Pathname;
        internal int DayOpens;
        internal int Saved;

        internal GridTest(string folder, bool rolling, bool native, bool explorer=false)
        {
            Directory.CreateDirectory(folder);
            Pathname = Path.Combine(folder,"planner.json");
            Planner = new PlannerStore(Pathname);
            Planner.AddQuickTask("가상 설계 검토");
            Settings = new DesktopPreferences(Path.Combine(folder,"layout.json"));
            var cfg = Settings.Size.Copy();
            cfg.WeekView=rolling;
            cfg.WeeksBefore=cfg.WeeksAfter=2;
            cfg.ShowLunar=false;
            Settings.Apply(cfg);
            Calendar = new CalendarView(delegate{},delegate{},(date,text)=>{Planner.AddQuickAppointment(date,text);Saved++;},
                delegate{},delegate{},delegate{},delegate{},Settings,new FolderArchive(Path.Combine(folder,"archive")));
            Calendar.DaySelected = day=>DayOpens++;
            Calendar.ReadRange = Planner.EventsBetween;
            Planner.Changed += delegate { Calendar.RefreshEvents(); };
            Window = new Window { Width=790,Height=610,Background=Ui.Surface,Title="가상 키보드 달력 검증" };
            WindowProbe.Isolate(Window);
            var panel = new DockPanel();
            var after = new Button{Content="다음", Height=25};
            DockPanel.SetDock(after,Dock.Bottom);
            panel.Children.Add(after);
            panel.Children.Add(Calendar);
            if (native)
            {
                Window.Show();
                Window.Activate();
                var parent = explorer ? NativeMethods.FindDesktopIconView(NativeMethods.GetShellWindow()) : new WindowInteropHelper(Window).Handle;
                if (parent == IntPtr.Zero) throw new InvalidOperationException("Explorer desktop view unavailable");
                var opts = new HwndSourceParameters("CtrlDesk 가상 바탕화면",746,545) {
                    ParentWindow=parent, PositionX=explorer ? -8500 : 0, PositionY=0,
                    WindowStyle=NativeMethods.ChildWindow | NativeMethods.ClipChildren | NativeMethods.ClipSiblings | 0x10000000,
                    ExtendedWindowStyle=NativeMethods.NoActivate | NativeMethods.NoParentNotify,
                    TreatAsInputRoot=true,UsesPerPixelTransparency=true };
                Native = new HwndSource(opts);
                Native.CompositionTarget.RenderMode=RenderMode.SoftwareOnly;
                Native.RootVisual=panel;
                if (explorer) Check(NativeMethods.GetParent(Native.Handle)==parent,"isolated synthetic calendar is attached directly to the Explorer desktop icon view");
            }
            else {Window.Content=panel; Window.Show();Window.Activate();}
            WindowProbe.Idle();
            Calendar.SetDate(Last,true);
            WindowProbe.Idle();
            Calendar.FocusSelectedDay();
            WindowProbe.Idle();
        }

        internal Border Cell(DateTime day)
        { return WindowProbe.All<Border>(Calendar).Single(b=>Equals(b.Tag,day)); }

        internal bool At(DateTime day)
        { return Calendar.SelectedDay==day && Cell(day).IsKeyboardFocused; }

        internal TextBox Input(DateTime day)
        {
            var name=PlannerStore.DayKey(day)+" 일정 입력";
            DependencyObject root=Native==null?(DependencyObject)Calendar:Application.Current.Windows.OfType<Window>().Single(win=>win.Title==name);
            return WindowProbe.Named<TextBox>(root,name);
        }

        public void Dispose()
        {
            if(Native!=null){Native.RootVisual=null;Native.Dispose();}
            Window.Close();
            WindowProbe.Idle();
        }
    }

    private static void Move(GridTest rig,Key key,DateTime expected)
    {
        KeyAt(rig.Cell(rig.Calendar.SelectedDay),key);
        Check(rig.At(expected),"day key " + key + " selects and focuses " + PlannerStore.DayKey(expected));
    }

    private static void Tab(GridTest rig)
    {
        var day=rig.Calendar.SelectedDay;
        var c=rig.Cell(day);
        Check(WindowProbe.All<Border>(rig.Calendar).Count(b=>b.Tag is DateTime && KeyboardNavigation.GetIsTabStop(b))==1,
            "one date in the calendar grid is a Tab stop");
        c.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
        WindowProbe.Idle();
        var before=Keyboard.FocusedElement as UIElement;
        Check(before!=null && !ReferenceEquals(before,c) && !(before is Border && ((Border)before).Tag is DateTime),"Shift+Tab leaves the grid");
        before.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        WindowProbe.Idle();
        Check(rig.At(day),"Tab from the previous control enters the selected day");
        c.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        WindowProbe.Idle();
        var after=Keyboard.FocusedElement as UIElement;
        Check(after!=null && !ReferenceEquals(after,c) && !c.IsAncestorOf(after),"Tab passes the grid in one step");
        after.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
        WindowProbe.Idle();
        Check(rig.At(day),"reverse Tab enters the same date");
    }

    private static void Editing(GridTest rig,bool rolling,bool native)
    {
        Check(rig.At(Last),"calendar reveal focuses December 31");
        var firstVisible=rig.Calendar.VisibleFirst;
        Move(rig,Key.Right,First);
        Check(rolling ? rig.Calendar.VisibleFirst==firstVisible : rig.Calendar.VisibleFirst!=firstVisible,
            rolling?"rolling view keeps visible weeks still across New Year":"monthly view displays January on the first day");
        var peer=UIElementAutomationPeer.CreatePeerForElement(rig.Cell(First));
        Check(peer!=null && peer.GetName()=="2027-01-01" && peer.GetItemStatus().Contains("선택") && rig.Cell(First).BorderThickness.Left>=2,
            "date focus has a visible outline and a named automation peer");
        if (!native) { rig.Window.Width=640;rig.Window.Height=520;WindowProbe.Idle(); }
        KeyAt(rig.Cell(First),Key.F2);
        var field=rig.Input(First);
        Check(field.IsKeyboardFocused && (native==(Window.GetWindow(rig.Calendar)==null)), "F2 focuses the editor on its actual hosting surface");
        field.Text="09:30 ";
        field.CaretIndex=field.Text.Length;
        var hangul=new Hangul(field);
        TextCompositionManager.StartComposition(hangul);
        hangul.Update("회");
        KeyAt(field,Key.Enter);
        KeyAt(field,Key.Escape);
        Check(ReferenceEquals(field,rig.Input(First)) && field.IsKeyboardFocused && rig.Saved==0 && rig.Calendar.SelectedDay==First,
            "Enter and Escape during Korean composition stay with the IME");
        hangul.Commit("회의");
        WindowProbe.Idle();
        Check(field.Text.Contains("회의") && rig.Saved==0,"committing a Korean syllable does not commit the calendar entry");
        field.Text="09:30 고객 회의";
        field.CaretIndex=field.Text.Length;
        KeyAt(field,Key.Left);
        Check(rig.Calendar.SelectedDay==First && field.IsKeyboardFocused && field.CaretIndex==field.Text.Length-1,
            "Left moves the text caret without changing the calendar date");
        var caret=field.CaretIndex;
        rig.Calendar.RefreshEvents();
        rig.Calendar.RefreshFolders();
        WindowProbe.Idle();
        Check(ReferenceEquals(field,rig.Input(First)) && field.CaretIndex==caret && field.Text=="09:30 고객 회의",
            "an agenda or archive refresh preserves the draft, caret and input window");
        using (var locked=new FileStream(rig.Pathname,FileMode.Open,FileAccess.Read,FileShare.None))
        {
            KeyAt(field,Key.Enter);
            var footer = WindowProbe.All<TextBlock>(rig.Calendar).Single(t=>t.Text.Contains("1월 1일") && t.Text.Contains("저장할 수"));
            Check(native || WindowProbe.InClientArea(rig.Window,footer),"save failure is readable in the footer outside the clipped date cell");
            Check(rig.Saved==0 && field.Text=="09:30 고객 회의" && field.IsKeyboardFocused &&
                WindowProbe.All<TextBlock>(rig.Calendar).Any(t=>t.IsVisible && t.Text.Contains("저장할 수")),
                "write failure leaves the draft, focus and a visible retry message on the date");
        }
        KeyAt(field,Key.Enter);
        Check(rig.At(First) && rig.Saved==1 && !WindowProbe.All<InlineEntry>(rig.Cell(First)).Any(),
            "successful retry returns focus to the saved day and closes its editor");
        if (native) Check(NativeMethods.GetFocus()==rig.Native.Handle,"Windows keyboard focus returns to the native calendar HWND");
        Check(WindowProbe.All<TextBlock>(rig.Calendar).Any(t=>t.Text.Contains("09:30 고객 회의") && t.Text.Contains("F2")),
            "focused date footer reveals the first meeting even in a narrow cell");
        var saved=new PlannerStore(rig.Pathname).EventsBetween(First,First);
        Check(saved.Length==1 && saved[0].Start==First.AddHours(9.5) && saved[0].Title=="고객 회의" && saved[0].Category==WorkCategory.Meeting,
            "restarting reads precisely one 09:30 Korean meeting");
        rig.Calendar.RefreshEvents();
        WindowProbe.Idle();
        Check(rig.At(First),"an idle refresh restores focus to the replacement date cell");
        if (!native)
        {
            Check(rig.At(First) && WindowProbe.InClientArea(rig.Window,rig.Cell(First)), "narrow window keeps the focused New Year date visible");

        }
        KeyAt(rig.Cell(First),Key.F2);
        field=rig.Input(First);
        field.Text="취소할 초안";
        field.CaretIndex=field.Text.Length;
        var cancel=new Hangul(field);
        TextCompositionManager.StartComposition(cancel);
        cancel.Update("회");
        KeyAt(field,Key.Escape);
        Check(field.IsKeyboardFocused && rig.Saved==1,"Escape during uncommitted composition leaves the draft open");
        cancel.Commit("");
        KeyAt(field,Key.Escape);
        Check(rig.At(First) && rig.Saved==1 && !WindowProbe.All<InlineEntry>(rig.Cell(First)).Any(),"Escape cancels the draft and returns to the same date");
        if (native)
        {
            NativeKey(rig.Native.Handle,0x25);
            Check(rig.At(Last),"native Left message after Escape reaches the calendar");
            NativeKey(rig.Native.Handle,0x71);
            var overlay=rig.Input(Last);
            var owner=Window.GetWindow(overlay);
            NativeKey(new WindowInteropHelper(owner).Handle,0x1b);
            Check(rig.At(Last) && NativeMethods.GetFocus()==rig.Native.Handle,"native F2 and Escape route into and back out of the Korean input window");
            NativeKey(rig.Native.Handle,0x27);
            Check(rig.At(First),"next native Right message reaches the new year again");
        }
        Tab(rig);
        Move(rig,Key.Left,Last);
        Move(rig,Key.Down,Last.AddDays(7));
        Move(rig,Key.Up,Last);
        Move(rig,Key.Home,CalendarView.Monday(Last));
        Move(rig,Key.End,CalendarView.Monday(Last).AddDays(6));
        Check(rig.DayOpens==0,"navigation never opens or assigns an appointment by itself");
        KeyAt(rig.Cell(rig.Calendar.SelectedDay),Key.Enter);
        Check(rig.DayOpens==1,"Enter on a date invokes the existing day-details action");
        rig.Calendar.SetDate(new DateTime(2028,1,31),true);
        rig.Calendar.FocusSelectedDay();
        WindowProbe.Idle();
        Move(rig,Key.PageDown,new DateTime(2028,2,29));
        Move(rig,Key.PageUp,new DateTime(2028,1,29));
        var other=WindowProbe.All<Button>(rig.Calendar).First(b=>b.IsVisible && b.Focusable);
        other.Focus();
        rig.Calendar.RefreshEvents();
        WindowProbe.Idle();
        Check(other.IsKeyboardFocused,"a background refresh never takes focus from the header");
        if (rolling)
        {
            var boundary=rig.Calendar.VisibleLast;
            rig.Calendar.SetDate(boundary);
            rig.Calendar.FocusSelectedDay();
            Move(rig,Key.Right,boundary.AddDays(1));
        }
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));}
    }

    private static void Dashboard(string root)
    {
        var dir=Path.Combine(root,"dashboard");
        Directory.CreateDirectory(dir);
        var planner=new PlannerStore(Path.Combine(dir,"planner.json"));
        var prefs=new DesktopPreferences(Path.Combine(dir,"layout.json"));
        var cfg=prefs.Size.Copy();
        cfg.ShowLunar=false;
        cfg.WeekView=false;
        prefs.Apply(cfg);
        planner.AddQuickAppointment(Last.AddDays(-1),"14:00 도면 R03 검토");
        planner.AddQuickTask("업체 회신 확인");
        using(var cloud=new CloudLibrary(Dispatcher.CurrentDispatcher,dir))
        using(var fx=new ExchangeRateFeed(Path.Combine(dir,"fx.json"),new Offline()))
        using(var desk=new DashboardView(cloud,planner,prefs,new PlannerEditor(planner,prefs),new FolderArchive(Path.Combine(dir,"archive")),fx,delegate{},delegate{},delegate{}))
        {
            var win=new Window{Content=desk,Width=1190,Height=700,Background=Ui.Surface};
            WindowProbe.Isolate(win);
            win.Show();
            win.Activate();
            var grid=WindowProbe.All<CalendarView>(desk).Single();
            grid.SetDate(Last,true);
            desk.FocusCalendar();
            WindowProbe.Idle();
            KeyAt((Border)Keyboard.FocusedElement,Key.Right);
            KeyAt((Border)Keyboard.FocusedElement,Key.F2);
            var field=WindowProbe.Named<TextBox>(grid,"2027-01-01 일정 입력");
            field.Text="09:30 고객 회의";
            KeyAt(field,Key.Enter);
            Check(grid.SelectedDay==First && Keyboard.FocusedElement is Border && Equals(((Border)Keyboard.FocusedElement).Tag,First) &&
                grid.EntriesOn(First).Any(e=>e.Title=="고객 회의"), "complete dashboard and sidebar refresh keep the meeting and keyboard cursor on January 1");
            WindowProbe.Snap(win,root,"calendar-keyboard");
            win.Close();
        }
    }

    private static void TravelKeys(GridTest rig)
    {
        var origin = new DateTime(2026,12,8);
        var expected = TimeZoneInfo.ConvertTimeFromUtc(new DateTime(2026,12,7,15,30,0,DateTimeKind.Utc), TimeZoneInfo.Local);
        rig.Calendar.SetDate(origin,true);
        rig.Calendar.FocusSelectedDay();
        WindowProbe.Idle();
        NativeKey(rig.Native.Handle, 0x71); // F2
        var input = rig.Input(origin);
        input.Text = "[서울] 00:30 가상 출장 회의";
        WindowProbe.Idle();
        Check(WindowProbe.All<TextBlock>(rig.Calendar).Any(t => t.Text.Contains("서울 12/8") && t.Text.Contains("박닌 12/7")),
            "Explorer desktop shows both dates while the native text-input window owns the keyboard");
        NativeKey(((HwndSource)PresentationSource.FromVisual(input)).Handle, 0x0d);
        Check(rig.At(expected.Date) && rig.Calendar.EntriesOn(expected.Date).Any(e=>e.Title=="가상 출장 회의" && e.Start==expected),
            "native Enter focuses the destination cell and shows the zoned meeting at the PC time");
        NativeKey(rig.Native.Handle, 0x27);
        Check(rig.At(expected.Date.AddDays(1)),"the next Windows arrow reaches the calendar after a cross-date save");
    }

    [STAThread] private static int Main(string[] args)
    {
        try
        {
            new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
            var root=Path.Combine(args[0],"calendar-keys");
            if(args.Length>1 && args[1]=="explorer")
            {
                using(var rig=new GridTest(Path.Combine(root,"explorer"),true,true,true)) { Editing(rig,true,true); TravelKeys(rig); }
                return 0;
            }
            foreach(var test in new[]{ "month", "rolling", "desktop" })
            {
                Console.WriteLine("Calendar input host: "+test);
                using(var rig=new GridTest(Path.Combine(root,test),test!="month",test=="desktop"))
                    Editing(rig,test!="month",test=="desktop");
            }
            Dashboard(root);
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
