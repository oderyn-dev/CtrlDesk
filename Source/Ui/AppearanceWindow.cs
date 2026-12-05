using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CtrlDesk
{
    internal sealed class AppearanceWindow : Window, IDisposable
    {
        private readonly DesktopPreferences preferences;
        private readonly DispatcherTimer saveTimer;
        private readonly StackPanel page = new StackPanel();
        private readonly List<Action> refresh = new List<Action>();
        private readonly Button[] tabs;
        private readonly Button layoutReset;
        private readonly TextBlock pageHeading=Ui.Text("",22,Ui.Ink,true);
        private readonly TextBlock message = Ui.Text("", 11, Ui.Warning);
        private readonly Action google, ai;
        private readonly CloudLibrary services;
        private readonly PlannerStore planner;
        private readonly FolderArchive archive;
        private readonly DeviceSyncService devices;
        private PortableBackupPanel portablePanel;
        private int selectedPage;
        private SubscriptionPanel calendarSharing;
        private WeatherSettings weatherForm;
        private WorkHoursSettings hoursForm;
        private bool exiting;

        internal AppearanceWindow(DesktopPreferences preferences, Action showAccounts, Action showAi = null,
            CloudLibrary services = null, PlannerStore planner = null, FolderArchive archive = null, DeviceSyncService devices = null)
        {
            this.preferences = preferences;
            google = showAccounts;
            ai = showAi;
            this.services = services;
            this.planner = planner;
            this.archive = archive;
            this.devices = devices;
            Title = "CtrlDesk 설정";
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            Background = Ui.Surface;
            FontFamily = Ui.Typeface;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
            saveTimer.Tick += delegate { SavePending(); };
            var body = new DockPanel { Margin = new Thickness(22,18,22,17) };
            var nav = new StackPanel { Width=112, Margin = new Thickness(0,0,16,0) };
            var names = new List<string>{"달력 보기","화면 배치","서비스 연결","생활·출장","프로그램"};
            if (planner != null && archive != null) names.Add("백업·복원");
            tabs = new Button[names.Count];
            for (int i=0;i<names.Count;i++)
            {
                var n=i;
                tabs[i]=Ui.Button(names[i],delegate { OpenPage(n); });
                tabs[i].Height=32;
                tabs[i].Margin=new Thickness(0,0,3,0);
                nav.Children.Add(tabs[i]);
            }
            var footer=new DockPanel { Margin=new Thickness(0,10,0,0) };
            var done=Ui.Button("완료",delegate { if(SaveLocationChanges())Dismiss(); },Ui.Accent,Ui.AccentInk);
            DockPanel.SetDock(done,Dock.Right);
            footer.Children.Add(done);
            DesktopSize prior=null;
            var revert=Ui.Button("되돌리기",null,null,Ui.Accent);
            revert.Visibility=Visibility.Collapsed;
            revert.Click+=delegate { if(prior!=null){preferences.Apply(prior);SetMessage(preferences.Save());prior=null;}revert.Visibility=Visibility.Collapsed; };
            var reset=layoutReset=Ui.Button("배치 기본값 복원",delegate {
                saveTimer.Stop(); prior=preferences.Size.Copy(); var s=prior.Copy(); var defaults=new DesktopSize();
                s.Width=s.Height=s.TasksWidth=0;s.Left=s.Top=0;s.FreePosition=false;s.Monitor="";s.Position=defaults.Position;
                s.BackgroundTransparency=defaults.BackgroundTransparency;s.EventTextSize=defaults.EventTextSize;s.ReadingMode=false;s.MiniMode=false;
                preferences.Apply(s);SetMessage(preferences.Save());revert.Visibility=Visibility.Visible;
            },null,Ui.Dim);
            DockPanel.SetDock(revert,Dock.Right);
            footer.Children.Add(revert);
            DockPanel.SetDock(reset,Dock.Left);
            footer.Children.Add(reset);
            footer.Children.Add(message);
            DockPanel.SetDock(footer,Dock.Bottom);
            body.Children.Add(footer);
            DockPanel.SetDock(nav,Dock.Left);
            body.Children.Add(nav);
            pageHeading.Margin=new Thickness(0,2,0,10);
            DockPanel.SetDock(pageHeading,Dock.Top);
            body.Children.Add(pageHeading);
            body.Children.Add(new ScrollViewer { Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled });
            Content=new Border { Background=Ui.Surface,BorderBrush=Ui.Line,BorderThickness=new Thickness(1),
                CornerRadius=new CornerRadius(6),Child=body };
            preferences.Changed += OnChange;
            if (services != null) services.Changed += OnCalendarsChanged;
            PreviewKeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Escape){e.Handled=true;Dismiss();}};
            Closing+=OnClosing;
            OpenPage(0);
        }

        internal void Open()
        {
            if (!IsVisible)
            {
                Width=WindowWidth();
                Height=Math.Min(660,SystemParameters.WorkArea.Height-12);
                MinWidth=Math.Min(455,Width);
                MinHeight=Math.Min(340,Height);
                OpenPage(0);
                Show();
            }
            if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
            Activate();
        }
        internal void OpenWeather(){Open();OpenPage(3);}
        internal void OpenDevices(){Open();OpenPage(2);}
        private bool SaveLocationChanges()
        {
            return (weatherForm == null || !weatherForm.Edited || weatherForm.ApplyChanges()) &&
                (hoursForm == null || !hoursForm.Edited || hoursForm.ApplyChanges());
        }

        private void OpenPage(int index)
        {
            if (IsVisible && !SaveLocationChanges()) return;
            weatherForm=null;
            hoursForm=null;
            calendarSharing=null;
            selectedPage=index;
            pageHeading.Text=tabs[index].Content.ToString();
            layoutReset.Visibility=index==1?Visibility.Visible:Visibility.Collapsed;
            for(int i=0;i<tabs.Length;i++) Paint(tabs[i],i==index);
            refresh.Clear();
            page.Children.Clear();
            if(index==0) CalendarPage();
            else if(index==1) LayoutPage();
            else if(index==2) ConnectionsPage();
            else if(index==4) ProgramPage();
            else if(index==5) AddDataSettings();
            else
            {
                var hours = new Expander { Header = "근무시간", Foreground = Ui.Ink, FontSize = 14,
                    Margin = new Thickness(0,2,0,10), Padding = new Thickness(0,5,0,0) };
                AutomationProperties.SetName(hours, "근무시간");
                hours.Content = hoursForm = new WorkHoursSettings(preferences);
                page.Children.Add(hours);
                Section("날씨").Children.Add(weatherForm = new WeatherSettings(preferences));
            }
            Refresh();
        }

        private static void Paint(Button b,bool active)
        {
            b.Background=active?Ui.Raised:Brushes.Transparent;
            b.Foreground=active?Ui.Accent:Ui.Dim;
            b.FontWeight=active?FontWeights.Bold:FontWeights.Normal;
        }

        private StackPanel Section(string title)
        {
            var panel=new StackPanel();
            panel.Children.Add(Ui.Text(title,14,Ui.Ink,true));
            page.Children.Add(new Border { BorderBrush=Ui.Line,BorderThickness=new Thickness(0,0,0,1),
                Padding=new Thickness(0,6,0,10),Margin=new Thickness(0,0,0,7),Child=panel });
            return panel;
        }

        private void CalendarPage()
        {
            var view=Section("표시할 기간");
            var modes=new UniformGrid{Columns=2, Margin=new Thickness(0,7,0,5)};
            foreach(var name in new[]{"월간","주 단위"})
            {
                bool rolling=name=="주 단위";
                var button=Ui.Button(name,delegate { Change(s=>{s.WeekView=rolling;s.DetailView=null;}); });
                modes.Children.Add(button);
                refresh.Add(()=>Paint(button,preferences.Size.WeekView==rolling));
            }
            view.Children.Add(modes);
            var span=new StackPanel();
            Step(span,"기준 주 이전","주",1,()=>preferences.Size.WeeksBefore,()=>0,()=>3,(s,v)=>s.WeeksBefore=v);
            Step(span,"기준 주 이후","주",1,()=>preferences.Size.WeeksAfter,()=>0,()=>3,(s,v)=>s.WeeksAfter=v);
            view.Children.Add(span);
            var summary=Ui.Text("",12,Ui.Dim);
            view.Children.Add(summary);
            refresh.Add(delegate {
                var s=preferences.Size; span.Visibility=s.WeekView?Visibility.Visible:Visibility.Collapsed;
                summary.Text=s.WeekView?"기준 주 포함 "+(1+s.WeeksBefore+s.WeeksAfter)+"주 표시":"한 달을 월요일부터 일요일까지 표시";
            });
            var holiday=Section("공휴일");
            var switches=new UniformGrid{Columns=2,Margin=new Thickness(0,7,0,3)};
            foreach(var vn in new[]{false,true})
            {
                bool vietnam=vn;
                var b=Ui.Button("",delegate { Change(s=>{if(vietnam)s.VietnamHolidays=!s.VietnamHolidays;else s.KoreanHolidays=!s.KoreanHolidays;});});
                AutomationProperties.SetName(b,vietnam?"베트남 공휴일 표시":"한국 공휴일 표시");
                refresh.Add(delegate{
                    bool on=vietnam?preferences.Size.VietnamHolidays:preferences.Size.KoreanHolidays;
                    b.Content=(on?"✓  ":"○  ")+(vietnam?"베트남  VN":"한국  KR");
                    Paint(b,on); if(on)b.Foreground=vietnam?Ui.NextWeekAccent:Ui.Sunday;
                });
                switches.Children.Add(b);
            }
            holiday.Children.Add(switches);
            holiday.Children.Add(CalculatorUi.Paragraph("2026–2027년 · 베트남 뗏·국경일은 정부 발표 일정 기준",11,Ui.Dim));
            var lunar=Section("음력 · 절기");
            var lunarSwitch=Ui.Button("",delegate { Change(s=>s.ShowLunar=!s.ShowLunar); });
            lunarSwitch.Margin=new Thickness(0,7,0,3);
            AutomationProperties.SetName(lunarSwitch,"음력과 절기 표시");
            refresh.Add(delegate{ bool on=preferences.Size.ShowLunar; lunarSwitch.Content=(on?"✓  ":"○  ")+"날짜 칸에 음력 날짜와 24절기 표시"; Paint(lunarSwitch,on); });
            lunar.Children.Add(lunarSwitch);
            lunar.Children.Add(CalculatorUi.Paragraph("한국 음력 기준 · 절기는 한국 시각으로 들어오는 날에 표시",11,Ui.Dim));
            var archive=Section("이력 폴더");
            var folderModes=new UniformGrid{Columns=2,Margin=new Thickness(0,7,0,3)};
            foreach(var weekly in new[]{false,true})
            {
                bool byWeek=weekly;
                var b=Ui.Button(byWeek?"주별 폴더":"일별 폴더",delegate { Change(s=>s.FolderByWeek=byWeek); });
                AutomationProperties.SetName(b,byWeek?"주별 이력 폴더":"일별 이력 폴더");
                folderModes.Children.Add(b);
                refresh.Add(()=>Paint(b,preferences.Size.FolderByWeek==byWeek));
            }
            archive.Children.Add(folderModes);
            var filing=new UniformGrid{Columns=2,Margin=new Thickness(0,2,0,4)};
            foreach(var link in new[]{false,true})
            {
                bool shortcut=link;
                var option=Ui.Button(shortcut?"원본 바로가기":"사본 보관",delegate {Change(s=>s.LinkArchive=shortcut);});
                filing.Children.Add(option);
                refresh.Add(()=>Paint(option,preferences.Size.LinkArchive==shortcut));
            }
            archive.Children.Add(filing);
            var folderNote=CalculatorUi.Paragraph("",11,Ui.Dim);
            archive.Children.Add(folderNote);
            refresh.Add(delegate{
                folderNote.Text=preferences.Size.FolderByWeek
                    ?"날짜 칸에 끌어 놓은 파일이 그 주 폴더로 들어갑니다 · 이력\\2026년\\48W (11.23~11.29). 왼쪽 주차 칸의 폴더 아이콘으로 엽니다. 이미 만든 일별 폴더는 그대로 둡니다."
                    :"날짜마다 폴더를 만듭니다 · 이력\\2026년\\11월\\11월30일. 날짜 칸의 클립 아이콘으로 엽니다.";
            });
        }

        private void LayoutPage()
        {
            var screens=NativeMethods.Monitors();
            var displayPreview=Section("바탕화면 미리보기");
            var preview=new Canvas { Height=87,Background=Ui.Raised,ClipToBounds=true,Margin=new Thickness(0,5,0,2) };
            displayPreview.Children.Add(preview);
            Action paint=delegate {
                preview.Children.Clear();
                if(screens.Count==0 || preview.ActualWidth<30)return;
                var l=screens.Min(m=>m.Bounds.Left);
                var top=screens.Min(m=>m.Bounds.Top);
                var scale=Math.Min((preview.ActualWidth-12)/(screens.Max(m=>m.Bounds.Right)-l),77.0/(screens.Max(m=>m.Bounds.Bottom)-top));
                var current=screens.FirstOrDefault(m=>m.Device==preferences.Size.Monitor)??screens.FirstOrDefault(m=>m.Primary)??screens[0];
                foreach(var m in screens){
                    double x=6+(m.Bounds.Left-l)*scale,y=5+(m.Bounds.Top-top)*scale,w=m.Bounds.Width*scale,h=m.Bounds.Height*scale;
                    var frame=new Border {Width=w,Height=h,BorderBrush=m==current?Ui.Accent:Ui.Line,BorderThickness=new Thickness(1),Background=Ui.Hover};
                    Canvas.SetLeft(frame,x);
                    Canvas.SetTop(frame,y);
                    preview.Children.Add(frame);
                    if(m!=current)continue;
                    var dpi=NativeMethods.DpiAt(new NativeMethods.Point {X=m.Work.Left+1,Y=m.Work.Top+1})/96.0;
                    var desktop=new Rect(0,0,m.Work.Width/dpi,m.Work.Height/dpi);
                    var bounds=DesktopLayout.Dashboard(desktop,preferences.Size);
                    var sample=new Border {Width=Math.Max(1,bounds.Width*scale*dpi),Height=Math.Max(1,bounds.Height*scale*dpi),
                        Background=Ui.PanelAt(preferences.Size.EffectiveTransparency),ClipToBounds=true,Child=Ui.Text(DateTime.Today.ToString("M월 d일")+"  업무 달력",11,Ui.Ink)};
                    Canvas.SetLeft(sample,x+(m.Work.Left-m.Bounds.Left+bounds.Left*dpi)*scale);
                    Canvas.SetTop(sample,y+(m.Work.Top-m.Bounds.Top+bounds.Top*dpi)*scale);
                    preview.Children.Add(sample);
                }
            };
            preview.SizeChanged+=delegate{paint();};
            refresh.Add(paint);
            if(screens.Count>1)
            {
                var display=Section("모니터");
                var choices=new UniformGrid{Columns=Math.Min(3,screens.Count),Margin=new Thickness(0,6,0,3)};
                for(int i=0;i<screens.Count;i++)
                {
                    var screen=screens[i];
                    var name="모니터 "+(i+1)+(screen.Primary?" · 주":"");
                    var b=Ui.Button(name+"\n"+screen.Bounds.Width+"×"+screen.Bounds.Height,delegate {Change(s=>s.Monitor=screen.Device);});
                    b.Margin=new Thickness(0,0,3,3);
                    AutomationProperties.SetName(b,name);
                    choices.Children.Add(b);
                    refresh.Add(delegate{
                        var chosen=preferences.Size.Monitor;
                        Paint(b,String.Equals(chosen,screen.Device,StringComparison.OrdinalIgnoreCase)||
                            (screen.Primary&&!screens.Exists(m=>String.Equals(m.Device,chosen,StringComparison.OrdinalIgnoreCase))));
                    });
                }
                display.Children.Add(choices);
                display.Children.Add(CalculatorUi.Paragraph("달력 머리의 이동 손잡이를 끌어 다른 모니터로 바로 옮길 수도 있어요.",11,Ui.Dim));
            }
            var layout=Section("바탕화면 고정 위치");
            var positions=new UniformGrid { Columns=2,Margin=new Thickness(0,6,0,0) };
            var order=new[]{DashboardPosition.TopLeft,DashboardPosition.TopRight,DashboardPosition.BottomLeft,DashboardPosition.BottomRight};
            var labels=new[]{"↖  왼쪽 위","오른쪽 위  ↗","↙  왼쪽 아래","오른쪽 아래  ↘"};
            for(int i=0;i<4;i++)
            {
                var pos=order[i];
                var b=Ui.Button(labels[i],delegate {Change(s=>{s.Position=pos;s.FreePosition=false;});});
                positions.Children.Add(b);
                refresh.Add(()=>Paint(b,!preferences.Size.FreePosition&&preferences.Size.Position==pos));
            }
            layout.Children.Add(positions);
            var placed=CalculatorUi.Paragraph("",11,Ui.Dim);
            layout.Children.Add(placed);
            refresh.Add(delegate{
                placed.Text=preferences.Size.FreePosition?"이동 손잡이로 직접 옮긴 위치예요. 모서리를 누르면 다시 모서리에 붙어요.":"달력 머리의 이동 손잡이를 끌면 원하는 곳으로 옮길 수 있어요.";
            });
            var read=Section("읽기 모드");
            var readSwitch=Ui.Button("",delegate { Change(s=>s.ReadingMode=!s.ReadingMode); });
            readSwitch.Margin=new Thickness(0,7,0,3);
            AutomationProperties.SetName(readSwitch,"읽기 모드");
            refresh.Add(delegate{ bool on=preferences.Size.ReadingMode; readSwitch.Content=(on?"✓  ":"○  ")+"배경을 불투명하게 · 바탕화면 사진이 비치지 않게"; Paint(readSwitch,on); });
            read.Children.Add(readSwitch);
            read.Children.Add(CalculatorUi.Paragraph("켜면 아래 배경 투명도 대신 불투명 배경을 씁니다. 글씨가 사진이나 다른 바탕화면 프로그램과 겹쳐 보일 때 켜세요.",11,Ui.Dim));
            var size=Section("화면 크기와 글자");
            Func<Rect> work=()=>SystemParameters.WorkArea;
            Func<double> width=()=>DesktopLayout.Dashboard(work(),preferences.Size).Width;
            Step(size,"전체 너비","px",40,width,()=>DesktopLayout.MinWidth(work()),()=>DesktopLayout.MaxWidth(work()),(s,v)=>s.Width=v);
            Step(size,"전체 높이","px",40,()=>DesktopLayout.Dashboard(work(),preferences.Size).Height,()=>DesktopLayout.MinHeight(work()),()=>DesktopLayout.MaxHeight(work()),(s,v)=>s.Height=v);
            Step(size,"할 일 너비","px",10,()=>DesktopLayout.TaskWidth(width(),preferences.Size.TasksWidth),()=>DesktopLayout.MinTaskWidth(width()),()=>DesktopLayout.MaxTaskWidth(width()),(s,v)=>s.TasksWidth=v);
            Step(size,"일정 글자","",1,()=>preferences.Size.EventTextSize,()=>DesktopSize.MinimumTextSize,()=>DesktopSize.MaximumTextSize,(s,v)=>s.EventTextSize=v);
            Step(size,"배경 투명도","%",5,()=>preferences.Size.BackgroundTransparency,()=>0,()=>DesktopSize.MaximumTransparency,(s,v)=>s.BackgroundTransparency=v);
            var mini=Ui.Button("미니 모드",delegate {Change(s=>s.MiniMode=!s.MiniMode);},Ui.Raised);
            size.Children.Add(mini);
            refresh.Add(()=>Paint(mini,preferences.Size.MiniMode));
        }

        private void Step(StackPanel host,string name,string unit,int step,Func<double> current,Func<double> min,Func<double> max,Action<DesktopSize,int> apply)
        {
            var row=new DockPanel{Margin=new Thickness(0,4,0,0)};
            var controls=new StackPanel{Orientation=Orientation.Horizontal};
            DockPanel.SetDock(controls,Dock.Right);
            Action<double> set=v=>Change(s=>apply(s,(int)Math.Round(Math.Max(min(),Math.Min(max(),v)))));
            var down=Ui.Button("−",delegate {set(current()-step);},Ui.Raised);
            down.Width=31;
            var up=Ui.Button("+",delegate {set(current()+step);},Ui.Raised);
            up.Width=31;
            AutomationProperties.SetName(down,name+" 줄이기");
            AutomationProperties.SetName(up,name+" 늘리기");
            var box=CalculatorUi.Input(name,"");
            box.Width=55;
            box.Height=27;
            box.Padding=new Thickness(2);
            box.TextAlignment=TextAlignment.Center;
            Action commit=delegate {
                int v;
                if(Int32.TryParse(box.Text,out v))set(v);
                box.Text=Math.Round(current()).ToString(CultureInfo.InvariantCulture);
            };
            box.LostKeyboardFocus+=delegate {commit();};
            box.PreviewKeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Enter){e.Handled=true;commit();box.SelectAll();}};
            controls.Children.Add(down);
            controls.Children.Add(box);
            controls.Children.Add(up);
            var label=Ui.Text(unit,11,Ui.Dim);
            label.Width=22;
            label.TextAlignment=TextAlignment.Right;
            controls.Children.Add(label);
            row.Children.Add(controls);
            var caption=Ui.Text(name,13,Ui.Ink);
            caption.MinWidth=83;
            DockPanel.SetDock(caption,Dock.Left);
            row.Children.Add(caption);
            var slider=new Slider{Minimum=min(),Maximum=Math.Max(min(),max()),IsSnapToTickEnabled=true,TickFrequency=1,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,8,0)};
            AutomationProperties.SetName(slider,name+" 조절");
            bool syncing=false;
            slider.ValueChanged+=delegate {if(!syncing)set(slider.Value);};
            row.Children.Add(slider);
            host.Children.Add(row);
            refresh.Add(delegate{syncing=true;try{slider.Minimum=min();slider.Maximum=Math.Max(min(),max());slider.Value=current();}finally{syncing=false;}});
            refresh.Add(delegate { if(!box.IsKeyboardFocusWithin)box.Text=Math.Round(current()).ToString(CultureInfo.InvariantCulture);
                down.IsEnabled=current()>min();up.IsEnabled=current()<max(); });
        }

        private void OnCalendarsChanged(object sender, EventArgs args) { if (calendarSharing != null) calendarSharing.Refresh(); }

        private void ConnectionsPage()
        {
            if (devices != null) Section("내 기기 연결").Children.Add(new DeviceSyncPanel(devices));
            var tools=Section("연결할 서비스");
            var calendar=Ui.Button("Google Calendar 연결",delegate {Dismiss();google();},Ui.Raised);
            calendar.Margin=new Thickness(0,8,0,5);
            tools.Children.Add(calendar);
            if(ai!=null)tools.Children.Add(Ui.Button("AI 서비스 설정…",delegate {Dismiss();ai();},Ui.Raised));
            tools.Children.Add(Ui.Button("날씨 지역 설정…",delegate {OpenPage(3);},null,Ui.Accent));
            if(services==null || planner==null)return;
            calendarSharing = new SubscriptionPanel(services);
            Section("구독 달력 공유 범위").Children.Add(calendarSharing);
            var subscriptions=Section("다른 달력 구독");
            var address=CalculatorUi.Input("ICS 구독 주소","");
            subscriptions.Children.Add(CalculatorUi.Field("ICS 주소 (https 또는 webcal)",address));
            var state=CalculatorUi.Paragraph(services.Feed.Status,12,Ui.Dim);
            var row=new WrapPanel();
            subscriptions.Children.Add(row);
            var subscribe=Ui.Button("구독 저장",null,Ui.Raised,Ui.Accent);
            var sync=Ui.Button("지금 갱신",null);
            var remove=Ui.Button("구독 해제",null);
            Action status=delegate {state.Text=services.Feed.Status;sync.Visibility=remove.Visibility=services.Feed.Configured?Visibility.Visible:Visibility.Collapsed;};
            Func<bool,Task> update=async replace=>{
                row.IsEnabled=false;
                state.Text="일정을 읽는 중…";
                try
                {
                    if(replace && String.IsNullOrWhiteSpace(address.Text)){state.Text="구독 주소를 입력하세요.";address.Focus();return;}
                    var ok=await services.Feed.Refresh(replace?address.Text:null);
                    if(ok && replace)address.Clear();
                    status();
                }
                catch(Exception e){state.Text=e.Message;}
                finally{row.IsEnabled=true;}
            };
            subscribe.Click+=async delegate {await update(true);};
            sync.Click+=async delegate {await update(false);};
            remove.Click+=delegate {try{services.Feed.Remove();status();}catch(IOException){state.Text="저장된 구독을 지우지 못했습니다.";}};
            foreach(var b in new[]{subscribe,sync,remove}){b.Margin=new Thickness(0,4,5,4);row.Children.Add(b);}
            subscriptions.Children.Add(state);
            status();
            var local=Section("일정 가져오기");
            local.Children.Add(CalculatorUi.Paragraph("ICS 파일을 내 일정에 복사합니다. 반복 일정은 오늘 기준 앞 1년부터 뒤 2년까지 가져옵니다.",11,Ui.Dim));
            var import=Ui.Button("ICS 파일 선택",null,Ui.Raised);
            import.Click+=async delegate {
                var dialog=new Microsoft.Win32.OpenFileDialog{Title="가져올 일정",Filter="iCalendar (*.ics)|*.ics",CheckFileExists=true};
                if(dialog.ShowDialog(this)!=true)return;
                import.IsEnabled=false;
                try {
                    var entries=await Task.Run(delegate{
                        if(new FileInfo(dialog.FileName).Length>3*1024*1024)throw new PlannerInputException("3 MB 이하의 파일을 선택하세요.");
                        return ICalendarReader.Read(File.ReadAllText(dialog.FileName),"file",DateTime.Today);
                    });
                    var added=planner.ImportCalendar(entries);
                    message.Text=added+"건 추가 · 이미 있는 일정 "+(entries.Length-added)+"건";
                }catch(Exception e){message.Text="가져오지 못했습니다. "+e.Message;}
                finally{import.IsEnabled=true;}
            };local.Children.Add(import);
        }

        private void ProgramPage()
        {
            var start=Section("시작");
            var autoStart=Ui.Button("",delegate {
                try{Installation.SetStartWithWindows(!Installation.StartsWithWindows);message.Text="";}
                catch(Exception e){message.Text="자동 실행을 바꾸지 못했어요. "+e.Message;}
                Refresh();
            });
            autoStart.Margin=new Thickness(0,8,0,4);
            AutomationProperties.SetName(autoStart,"Windows 시작 시 자동 실행");
            refresh.Add(delegate{
                bool on;
                try{on=Installation.StartsWithWindows;}catch(Exception){on=false;}
                autoStart.Content=(on?"✓  ":"○  ")+"Windows 시작 시 자동 실행";Paint(autoStart,on);
            });
            start.Children.Add(autoStart);
            start.Children.Add(CalculatorUi.Paragraph("켜 두면 로그인할 때 달력이 바탕화면에만 조용히 붙습니다.",11,Ui.Dim));
            var place=Section("설치");
            place.Children.Add(CalculatorUi.Paragraph("CtrlDesk "+AppUpdate.Label+" · "+(Installation.RunningInstalled?"설치됨  "+Installation.Directory:
                "설치하지 않고 실행 중  "+Installation.CurrentExe),11,Ui.Dim));
            var updates=Section("버전 · 업데이트");
            if(AppUpdate.ReleaseBuild)
            {
                updates.Children.Add(CalculatorUi.Paragraph("설치 버전  "+Installation.Version,12,Ui.Ink));
                updates.Children.Add(Ui.Button("GitHub에서 최신 설치 파일 받기",delegate {
                    try{DesktopLink.Open(new Uri(AppUpdate.ReleasePage));}catch(Exception e){message.Text=e.Message;}
                },Ui.Raised));
            }
            else AddGitUpdateControls(updates);
            var shortcut=Ui.Button("바탕화면 바로가기 만들기",delegate {
                try{Installation.CreateDesktopShortcut();message.Text="바탕화면에 CtrlDesk 바로가기를 만들었어요.";}
                catch(Exception e){message.Text="바로가기를 만들지 못했어요. "+e.Message;}
            },Ui.Raised);
            shortcut.Margin=new Thickness(0,8,0,5);
            place.Children.Add(shortcut);
            if(!Installation.RunningInstalled)
                place.Children.Add(CalculatorUi.Paragraph("바탕화면과 시작 메뉴에 설치하려면 CtrlDesk-Setup.exe를 실행하세요.",11,Ui.Dim));
            else
                place.Children.Add(CalculatorUi.Paragraph("제거는 Windows 설정 → 앱 → 설치된 앱 → CtrlDesk에서 합니다. 일정 데이터는 남습니다.",11,Ui.Dim));
            if (archive == null || planner == null) AddDataSettings();
            else page.Children.Add(Ui.Button("백업·복원 열기",delegate { OpenPage(5); },null,Ui.Accent));
        }

        private void AddGitUpdateControls(StackPanel updates)
        {
            var versionLine=CalculatorUi.Paragraph("",12,Ui.Ink);
            var sourceLine=CalculatorUi.Paragraph("",11,Ui.Dim);
            updates.Children.Add(versionLine);
            updates.Children.Add(sourceLine);
            Action describe=delegate{
                versionLine.Text="현재 버전  CtrlDesk "+AppUpdate.Label;
                var problem=AppUpdate.Problem;
                sourceLine.Text=problem??("소스 폴더  "+AppUpdate.Repository+"  ·  브랜치 "+AppUpdate.Branch+"\n1시간마다 새 커밋을 확인해 알림 영역에 알려 줍니다.");
                sourceLine.Foreground=problem==null?Ui.Dim:Ui.Warning;
            };
            describe();
            var actions=new WrapPanel{Margin=new Thickness(0,8,0,4)};
            var check=Ui.Button("업데이트 확인",null,Ui.Raised);
            var now=Ui.Button("지금 업데이트",delegate{Program.StartUpdate();message.Text="업데이트 창이 열렸어요. 빌드가 끝나면 CtrlDesk가 새 버전으로 다시 시작합니다.";},Ui.Accent,Ui.AccentInk);
            var pick=Ui.Button("소스 폴더 선택",null,Ui.Raised);
            check.Margin=now.Margin=pick.Margin=new Thickness(0,0,6,4);
            AutomationProperties.SetName(check,"업데이트 확인");
            AutomationProperties.SetName(now,"지금 업데이트");
            AutomationProperties.SetName(pick,"소스 폴더 선택");
            check.Click+=async delegate {
                if(!AppUpdate.Available){message.Text=AppUpdate.Problem??"소스 폴더를 확인하세요.";return;}
                check.IsEnabled=false;
                message.Text="GitHub에서 새 커밋을 확인하는 중…";
                var newer=await AppUpdate.NewerCommit();
                check.IsEnabled=true;
                message.Text=newer==null?"최신 버전이에요. ("+AppUpdate.Label+")":"새 버전이 있어요 ("+newer.Substring(0,Math.Min(7,newer.Length))+"). [지금 업데이트]를 누르세요.";
            };
            pick.Click+=delegate {
                var dialog=new System.Windows.Forms.FolderBrowserDialog{Description="git으로 받은 CtrlDesk 소스 폴더 (예: C:\\Users\\...\\PJT\\ctrldesk)",ShowNewFolderButton=false};
                if(!String.IsNullOrEmpty(AppUpdate.Repository)&&System.IO.Directory.Exists(AppUpdate.Repository))dialog.SelectedPath=AppUpdate.Repository;
                using(dialog){
                    if(dialog.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
                    try{AppUpdate.ChooseRepository(dialog.SelectedPath);message.Text="소스 폴더를 저장했어요.";}
                    catch(Exception e){message.Text=e.Message;}
                }
                describe();
            };
            actions.Children.Add(check);
            actions.Children.Add(now);
            actions.Children.Add(pick);
            updates.Children.Add(actions);
        }

        private void AddDataSettings()
        {
            if (planner != null && archive != null)
            {
                if (portablePanel == null) portablePanel = new PortableBackupPanel(planner,archive);
                page.Children.Add(portablePanel);
            }
            var data=Section("기록과 저장 위치");
            if(planner!=null){
                data.Children.Add(Ui.Button("일정·할 일·회의 기록 내보내기",delegate {
                    var pickFile=new Microsoft.Win32.SaveFileDialog{Title="업무 기록 백업",Filter="CtrlDesk 기록 (*.json)|*.json",
                        FileName="CtrlDesk-"+DateTime.Today.ToString("yyyy-MM-dd")+".json"};
                    if(pickFile.ShowDialog(this)!=true)return;
                    try{planner.Backup(pickFile.FileName);message.Text="업무 기록을 저장했습니다.";}catch(Exception e){message.Text=e.Message;}
                },Ui.Raised));
                data.Children.Add(CalculatorUi.Paragraph("JSON은 기록과 기존 보관 경로를 내보냅니다. 첨부 파일까지 옮길 때는 위의 ZIP 백업을 사용하세요.",11,Ui.Dim));
            }
            if (archive != null)
                data.Children.Add(Ui.Button("이력 폴더 열기",delegate {
                    try { Directory.CreateDirectory(archive.Root); ProjectDesk.RevealPath(archive.Root); }
                    catch (Exception e) { message.Text=e.Message; }
                },null,Ui.Accent));
            var local = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WorkCalendar");
            var showData = Ui.Button("설정 저장 폴더 열기",delegate {
                try { ProjectDesk.RevealPath(local); } catch (Exception e) { message.Text=e.Message; }
            },null,Ui.Accent);
            showData.ToolTip = local;
            data.Children.Add(showData);
        }

        private void Change(Action<DesktopSize> edit)
        {
            var next=preferences.Size.Copy();
            edit(next);
            preferences.Apply(next);
            saveTimer.Stop();
            saveTimer.Start();
        }
        private void OnChange(object sender,EventArgs e){Refresh();}
        private void Refresh()
        {
            foreach(var action in refresh)action();
        }
        private static double WindowWidth(){return Math.Min(694,SystemParameters.WorkArea.Width-12);}
        private void SavePending(){if(!saveTimer.IsEnabled)return;saveTimer.Stop();SetMessage(preferences.Save());}
        private void SetMessage(bool valid){message.Text=valid?"":"설정 저장 실패";}
        private void Dismiss(){Keyboard.ClearFocus();SavePending();Hide();}
        private void OnClosing(object sender,CancelEventArgs e){if(!exiting){e.Cancel=true;Dismiss();}}
        public void Dispose(){exiting=true;SavePending();preferences.Changed-=OnChange;if(services!=null)services.Changed-=OnCalendarsChanged;if(IsLoaded)Close();}
    }
}
