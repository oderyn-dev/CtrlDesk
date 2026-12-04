using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("CtrlDesk")]
[assembly: AssemblyDescription("일정과 할 일, 날짜별 이력을 모은 Windows 바탕화면 달력")]
[assembly: AssemblyProduct("CtrlDesk")]
[assembly: AssemblyVersion("1.8.20.0")]
[assembly: AssemblyFileVersion("1.8.20.0")]
#if CTRLDESK_RELEASE
[assembly: AssemblyMetadata("CtrlDesk.Channel", "Release")]
#endif
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace WorkCalendar
{
    internal static class Program
    {
        private enum LaunchView { Calendar, Search, Desktop }

        private const string AppTitle = "CtrlDesk";
        internal const string InstanceName = @"Local\WorkCalendar.Desktop";
        private const string ShowSearchName = @"Local\WorkCalendar.ShowSearch";
        private const string ShowCalendarName = @"Local\WorkCalendar.ShowCalendar";
        private static readonly string DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WorkCalendar");

        [STAThread]
        private static void Main(string[] args)
        {
            var initialView = LaunchView.Calendar;
            var uninstall = false;
            var update = false;
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == "--uninstall") uninstall = true;
                if (args[i] == "--update") update = true;
                if (args[i] == "--search")
                    initialView = LaunchView.Search;
                else if (args[i] == "--calendar")
                    initialView = LaunchView.Calendar;
                else if (args[i] == "--desktop-only")
                    initialView = LaunchView.Desktop;
            }

            if (uninstall)
            {
                var uninstaller = Path.Combine(Installation.Directory, "Uninstall.exe");
                if (File.Exists(uninstaller))
                {
                    try { Process.Start(new ProcessStartInfo(uninstaller) { UseShellExecute = true }); }
                    catch (System.ComponentModel.Win32Exception e) { MessageBox.Show(e.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error); }
                    return;
                }
                if (MessageBox.Show("CtrlDesk를 제거할까요?\n일정·설정 데이터와 이력 폴더는 그대로 남겨 둡니다.", AppTitle,
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                try { Installation.Uninstall(); MessageBox.Show("CtrlDesk를 제거했어요.", AppTitle); }
                catch (Exception e) { MessageBox.Show("제거하지 못했어요.\n" + e.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error); }
                return;
            }
            // Started by Update.ps1: replace the installed copy without asking, keep the shortcuts, and start again.
            if (update && !Installation.RunningInstalled)
            {
                try { Installation.Install(true, !Installation.IsInstalled || Installation.StartsWithWindows); }
                catch (Exception e)
                {
                    MessageBox.Show("업데이트하지 못했어요.\n" + e.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                Process.Start(Installation.InstalledExe);
                return;
            }
            var installed = false;
            using (var instance = new Mutex(false, InstanceName))
            using (var openSearch = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSearchName))
            using (var openCalendar = new EventWaitHandle(false, EventResetMode.AutoReset, ShowCalendarName))
            {
                bool ownsInstance;
                try { ownsInstance = instance.WaitOne(0); }
                catch (AbandonedMutexException) { ownsInstance = true; }
                if (!ownsInstance)
                {
                    if (initialView == LaunchView.Desktop) return;
                    AllowExistingWindowActivation();
                    (initialView == LaunchView.Search ? openSearch : openCalendar).Set();
                    return;
                }
                if (!Installation.RunningInstalled && initialView != LaunchView.Desktop &&
                    (Installation.IsInstalled || !Installation.PortableAccepted))
                {
                    SetupChoice choice;
                    try { choice = SetupWindow.Ask(Installation.IsInstalled); }
                    finally { instance.ReleaseMutex(); }
                    if (choice == SetupChoice.Cancel) return;
                    installed = choice == SetupChoice.Install;
                    if (!installed)
                    {
                        try { ownsInstance = instance.WaitOne(0); }
                        catch (AbandonedMutexException) { ownsInstance = true; }
                        if (!ownsInstance) return;
                    }
                }
                if (!installed)
                {
                    try { Run(initialView, openSearch, openCalendar); }
                    catch (Exception e)
                    {
                        MessageBox.Show("업무 달력을 시작하지 못했어요.\n" + e.Message, AppTitle,
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    finally { instance.ReleaseMutex(); }
                }
            }
            if (installed) Process.Start(Installation.InstalledExe);
        }

        private const string UpdateTitle = "CtrlDesk 새 버전";

        internal static void BindNotificationClick(Forms.NotifyIcon tray, Action openInbox, Action showUpdate, Action showCalendar)
        {
            // Legacy tray callbacks have no occurrence argument. Opening a picker keeps actions tied to the user's selection.
            tray.BalloonTipClicked += delegate
            {
                if (tray.BalloonTipTitle == ReminderClock.AgendaBalloon) openInbox();
                else if (tray.BalloonTipTitle == UpdateTitle) showUpdate();
                else showCalendar();
            };
        }

        internal static void StartUpdate()
        {
            try { AppUpdate.Start(); }
            catch (Exception e) { MessageBox.Show("업데이트를 시작하지 못했어요.\n" + e.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        private static void AllowExistingWindowActivation()
        {
            var listener = NativeMethods.FindWindowEx(SearchHotkey.MessageWindowParent, IntPtr.Zero, null, SearchHotkey.WindowCaption);
            if (listener == IntPtr.Zero) return;
            uint processId;
            if (NativeMethods.GetWindowThreadProcessId(listener, out processId) != 0 && processId != 0)
                NativeMethods.AllowSetForegroundWindow(processId);
        }

        private static void Run(LaunchView initialView, EventWaitHandle openSearch, EventWaitHandle openCalendar)
        {
            Forms.Application.EnableVisualStyles();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var dispatcher = app.Dispatcher;
            CrashLog.Install(app, DataDirectory);
            var planner = new PlannerStore(Path.Combine(DataDirectory, "planner.json"));
            var preferences = new DesktopPreferences(Path.Combine(DataDirectory, "layout.json"));
            var editor = new PlannerEditor(planner, preferences);
            var archive = new FolderArchive(Installation.ArchiveFolder(Installation.ProgramDirectory()));
            archive.Watch();
            CalculatorWindow calculator = null;
            Action<FeederScenario> openCalculator = delegate(FeederScenario scenario)
            {
                if (calculator == null)
                {
                    calculator = new CalculatorWindow();
                    calculator.Closed += delegate { calculator = null; };
                    calculator.Show();
                }
                if (scenario != null) calculator.FromDesktop(scenario);
                if (calculator.WindowState == WindowState.Minimized) calculator.WindowState = WindowState.Normal;
                calculator.Activate();
            };
            Action showCalculator = delegate {openCalculator(null);};

            using (var cloud = new CloudLibrary(dispatcher))
            using (var exchange = new ExchangeRateFeed(Path.Combine(DataDirectory, "exchange-vnd.json")))
            using (var accounts = new AccountWindow(cloud, preferences))
            using (var search = new SearchWindow(cloud, planner, editor, preferences))
            using (var ai = new AiAssistant(Path.Combine(DataDirectory, "ai-connection.dat")))
            using (var weather=new WeatherForecasts(Path.Combine(DataDirectory,"weather")))
            using (var devices = new DeviceSyncService(planner, cloud, dispatcher, Path.Combine(DataDirectory,"device-sync.dat")))
            using (var appearance = new AppearanceWindow(preferences, accounts.Open, ai.OpenSettings, cloud, planner, archive, devices))
            using (var dashboard = new DashboardView(cloud, planner, preferences, editor, archive, exchange,
                search.Open, appearance.Open, showCalculator, ai: ai, openFeeder: openCalculator, weather:weather, weatherSettings:appearance.OpenWeather))
            using (var desktop = new DesktopSurface(dashboard, preferences))
            using (var hotkey = new SearchHotkey(() => search.Open(null)))
            using (var menu = new Forms.ContextMenuStrip())
            using (var iconStream = typeof(Program).Assembly.GetManifestResourceStream("WorkCalendar.Calendar.ico"))
            using (var icon = new System.Drawing.Icon(iconStream, Forms.SystemInformation.SmallIconSize))
            using (var tray = new Forms.NotifyIcon { Icon = icon, Text = AppTitle })
            using (var reminders = new ReminderClock(Path.Combine(DataDirectory, "reminders.json"), planner, cloud, tray, () => preferences.Size.Audience, preferences: preferences))
            {
                app.MainWindow = search;
                search.ArchiveRoot = archive.Root;
                search.OpenHit = dashboard.OpenHit;
                DeviceSyncService.Current = devices;
                search.LocalEvents = dashboard.SearchLocalEvents;
                Action revealCalendar = desktop.Reveal;
                tray.ContextMenuStrip = menu;
                tray.MouseDoubleClick += delegate(object sender, Forms.MouseEventArgs e)
                {
                    if (e.Button == Forms.MouseButtons.Left) revealCalendar();
                };
                var updateItem = new Forms.ToolStripMenuItem("새 버전 업데이트", null, delegate { StartUpdate(); }) { Visible = false };
                BindNotificationClick(tray, reminders.OpenInbox,
                    delegate { menu.Show(Forms.Cursor.Position); updateItem.Select(); }, revealCalendar);
                preferences.Changed += reminders.SourceChanged;
                string offered = null;
                Func<Task> checkUpdate = async delegate
                {
                    var newer = await AppUpdate.NewerCommit();
                    if (newer == null || newer == offered) return;
                    offered = newer;
                    updateItem.Text = "새 버전 업데이트 (" + newer.Substring(0, Math.Min(7, newer.Length)) + ")";
                    updateItem.Visible = true;
                    tray.BalloonTipTitle = UpdateTitle;
                    tray.ShowBalloonTip(10000, UpdateTitle, "알림을 누른 뒤 새 버전 업데이트를 선택하세요.", Forms.ToolTipIcon.Info);
                };
                var updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
                updateTimer.Tick += async delegate { await checkUpdate(); };
                var searchItem = hotkey.Registered ? "검색    Ctrl+Alt+Space" : "검색";
                menu.Items.Add("바탕화면 달력 보기", null, delegate { revealCalendar(); });
                menu.Items.Add("화면 설정", null, delegate { appearance.Open(); });
                menu.Items.Add("전장 계산기", null, delegate { showCalculator(); });
                menu.Items.Add("AI 비서", null, delegate { ai.OpenAssistant(); });
                var handoffInbox = menu.Items.Add("받은 텍스트", null, delegate { appearance.OpenDevices(); });
                Action updateHandoffs = delegate {
                    var count = devices.Inbox().Length;
                    handoffInbox.Visible = count > 0;
                    handoffInbox.Text = "받은 텍스트 (" + count + ")";
                };
                devices.Changed += delegate { updateHandoffs(); };
                updateHandoffs();
                menu.Items.Add(reminders.Menu());
                menu.Items.Add(searchItem, null, delegate { search.Open(null); });
                menu.Items.Add(updateItem);
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("종료", null, delegate { app.Shutdown(); });

                var searchActivation = ThreadPool.RegisterWaitForSingleObject(openSearch, delegate
                {
                    dispatcher.BeginInvoke(new Action(() => search.Open(null)));
                }, null, Timeout.Infinite, false);
                var calendarActivation = ThreadPool.RegisterWaitForSingleObject(openCalendar, delegate
                {
                    dispatcher.BeginInvoke(revealCalendar);
                }, null, Timeout.Infinite, false);
                var exitRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Installation.ExitName);
                var exitActivation = ThreadPool.RegisterWaitForSingleObject(exitRequest, delegate
                {
                    dispatcher.BeginInvoke(new Action(app.Shutdown));
                }, null, Timeout.Infinite, true);
                try
                {
                    app.Startup += async delegate
                    {
                        desktop.Start();
                        cloud.Start();
                        exchange.Start();
                        tray.Visible = true;
                        reminders.Start();
                        if (AppUpdate.Available)
                        {
                            updateTimer.Start();
                            var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                            first.Tick += async delegate { first.Stop(); await checkUpdate(); };
                            first.Start();
                        }
                        if (initialView == LaunchView.Search)
                            search.Open(null);
                        else if (initialView == LaunchView.Calendar)
                            revealCalendar();
                        await cloud.Refresh();
                    };
                    app.Run();
                }
                finally
                {
                    searchActivation.Unregister(null);
                    calendarActivation.Unregister(null);
                    exitActivation.Unregister(null);
                    exitRequest.Dispose();
                    preferences.Changed -= reminders.SourceChanged;
                    updateTimer.Stop();
                    tray.Visible = false;
                    CrashLog.Uninstall(app);
                }
            }
        }

    }

    internal sealed class SearchHotkey : Forms.NativeWindow, IDisposable
    {
        internal const string WindowCaption = "WorkCalendar Search Shortcut";
        internal static readonly IntPtr MessageWindowParent = new IntPtr(-3);
        private const int Identifier = 1;
        private const uint Alt = 0x0001;
        private const uint Control = 0x0002;
        private const uint NoRepeat = 0x4000;
        private const uint Space = 0x20;
        private readonly Action invokeSearch;
        internal bool Registered { get; private set; }

        internal SearchHotkey(Action invokeSearch)
        {
            this.invokeSearch = invokeSearch;
            CreateHandle(new Forms.CreateParams { Caption = WindowCaption, Parent = MessageWindowParent });
            Registered = NativeMethods.RegisterHotKey(Handle, Identifier, Alt | Control | NoRepeat, Space);
        }

        protected override void WndProc(ref Forms.Message message)
        {
            if (message.Msg == NativeMethods.HotKeyMessage && message.WParam.ToInt64() == Identifier)
            {
                invokeSearch();
                return;
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (Registered)
                NativeMethods.UnregisterHotKey(Handle, Identifier);
            DestroyHandle();
        }
    }
}
