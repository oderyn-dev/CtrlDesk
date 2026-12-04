using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace CtrlDesk
{
    internal sealed class DashboardView : Grid, IDisposable
    {
        private enum GripKind { Width, Height, Tasks }
        private readonly CloudLibrary cloud;
        private readonly PlannerStore planner;
        private readonly DesktopPreferences preferences;
        private readonly PlannerEditor editor;
        private readonly FolderArchive archive;
        private readonly CalendarView calendar;
        private ProjectDesk work;
        private DeletedItemsWindow deletedWindow;
        private PlannerRecoveryWindow recoveryWindow;
        private readonly Button recoveryAction;
        private string shownStorageNotice;
        private readonly AiAssistant assistant;
        private readonly StackPanel waiting = new StackPanel();
        private readonly Border mini = new Border();
        private DockPanel normalRail;
        private readonly ContentControl railBody = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        private DateTime? detailDate;
        private string pickingTask;
        private CancellationTokenSource findRequest;
        private string findPhrase;
        private readonly TextBlock miniText = Ui.Text("",14,Ui.Ink);
        private readonly ColumnDefinition leftEdge = new ColumnDefinition();
        private readonly ColumnDefinition rightEdge = new ColumnDefinition();
        private readonly ColumnDefinition taskColumn = new ColumnDefinition();
        private readonly RowDefinition topEdge = new RowDefinition();
        private readonly RowDefinition bottomEdge = new RowDefinition();
        private readonly Thumb leftGrip, rightGrip, topGrip, bottomGrip;
        private readonly Border taskCard;
        private readonly ExchangeRateCard exchangeCard;
        private readonly WeatherCard weatherCard;
        private readonly UpcomingAgenda agenda;
        private readonly UpcomingAgenda nextMeetings;
        private readonly FieldTools fieldTools;
        private readonly TextBlock dueMilestone = Ui.Text("", 11, Ui.NextWeekAccent, true);
        private readonly StackPanel taskRows = new StackPanel();
        private readonly StackPanel doneRows = new StackPanel();
        private readonly Expander completed = new Expander();
        private readonly TextBlock taskStatus;
        private int localRevision = -1;
        private CalendarEntry[] lastGoogle;
        private CalendarEntry[] gridAppointments = new CalendarEntry[0];
        private CalendarEntry[] followUps = new CalendarEntry[0];
        private TodoEntry[] lastTasks, observedTasks;
        private CalendarAudience currentAudience;
        private int transparency = -1;
        private int textSize;

        internal Func<DateTimeOffset> MeetingClock = () => DateTimeOffset.UtcNow;
        private readonly Func<DateTime> currentTime;

        internal DashboardView(CloudLibrary cloud, PlannerStore planner, DesktopPreferences preferences,
            PlannerEditor editor, FolderArchive archive, ExchangeRateFeed exchange, Action<string> search, Action showAppearance, Action showCalculator,
            AiAssistant ai = null, Action<FeederScenario> openFeeder = null, WeatherForecasts weather=null, Action weatherSettings=null, Func<DateTime> currentTime=null)
        {
            this.cloud = cloud;
            this.currentTime = currentTime ?? (() => DateTime.Now);
            this.planner = planner;
            this.preferences = preferences;
            this.editor = editor;
            this.archive = archive;
            assistant = ai;
            archive.ByWeek = preferences.Size.FolderByWeek;
            archive.LinkImports = preferences.Size.LinkArchive;
            if (ai != null) { ai.Planner = planner; ai.Calendars = cloud; }
            UseLayoutRounding = true;
            FormControls.StyleScrolling(this);
            ColumnDefinitions.Add(leftEdge);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DesktopLayout.Divider) });
            ColumnDefinitions.Add(taskColumn);
            ColumnDefinitions.Add(rightEdge);
            RowDefinitions.Add(topEdge);
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(bottomEdge);

            calendar = new CalendarView(cloud.SetVisibleMonth, day => editor.Appointment(day),
                (date,text)=>planner.AddQuickAppointment(date,text,DefaultActivity), OpenEvent, search, showAppearance, showCalculator, preferences, archive, planner.RenameMemo, ai, planner.SetColor);
            calendar.ReadRange = GridEntries;
            calendar.OpenMeetingOptions = ShowMeetingOptions;
            calendar.ReadDisplayZone = () => planner.DisplayZone;
            calendar.ReadAppointments = (first, last) => first >= calendar.VisibleFirst && last <= calendar.VisibleLast
                ? gridAppointments : AppointmentsBetween(first, last);
            calendar.SetEventExclusion = delegate(CalendarEntry entry, bool exclude) {
                try { cloud.SetEventExclusion(entry, exclude); }
                catch (Exception e) { calendar.ShowNotice(e.Message); }
            };
            calendar.AttachWorkspace(OpenWorkspace, EditEntry, MoveEntry, delegate {
                try { planner.Undo(); calendar.ShowNotice("최근 변경을 되돌렸습니다."); }
                catch (PlannerInputException e) { calendar.ShowNotice(e.Message); }
                catch (IOException) { calendar.ShowNotice("되돌리기를 저장하지 못했습니다."); }
                catch (UnauthorizedAccessException) { calendar.ShowNotice("데이터 폴더 권한을 확인하세요."); }
            }, () => planner.CanUndo, ShowDeletedItems, () => planner.HasRecentlyDeleted(preferences.Size.Audience));
            calendar.InlineSearch = SearchRail;
            calendar.DaySelected = SelectCalendarDay;
            calendar.ConflictTimesOn = ConflictTimesOn;
            calendar.AssignTask = AssignTask;
            calendar.ReturnToOverview = ShowOverview;
            Grid.SetColumn(calendar, 1);
            Grid.SetRow(calendar, 1);
            Children.Add(calendar);

            calendar.AddMoveHandle(MoveHandle());

            var todoPanel = new DockPanel { LastChildFill = true };
            normalRail = todoPanel;
            nextMeetings = new UpcomingAgenda(SelectAgenda, IsMeeting, true);
            DockPanel.SetDock(nextMeetings, Dock.Top);
            todoPanel.Children.Add(nextMeetings);
            var heading = new DockPanel { LastChildFill = true, Height = 34, Margin = new Thickness(0, 0, 0, 9) };
            taskStatus = Ui.Text("", 11, Ui.Dim);
            DockPanel.SetDock(taskStatus, Dock.Right);
            heading.Children.Add(taskStatus);
            heading.Children.Add(Ui.Text("내 할 일", 18, Ui.Ink, true));
            DockPanel.SetDock(heading, Dock.Top);
            todoPanel.Children.Add(heading);
            var taskInput = new InlineEntry("할 일 바로 입력", "할 일 입력 · Enter", "", 31,
                text=>planner.AddQuickTask(text,DefaultActivity), help: "예: 내일 오후 2시~3시 고객사 회의 @본사 / 12/3 도면 회신 / 매주 월 09:00 주간회의 · [서울] 내일 00:30 고객 회의. Enter로 저장합니다.",
                onInput: line => calendar.PreviewZone(line, DateTime.Today, false));
            taskInput.Margin = new Thickness(0, 0, 0, 12);
            DockPanel.SetDock(taskInput, Dock.Top);
            todoPanel.Children.Add(taskInput);
            dueMilestone.TextWrapping=TextWrapping.Wrap;
            dueMilestone.Visibility=Visibility.Collapsed;
            DockPanel.SetDock(dueMilestone,Dock.Top);
            todoPanel.Children.Add(dueMilestone);
            exchangeCard = new ExchangeRateCard(exchange, preferences);
            var taskList = new StackPanel();
            agenda = new UpcomingAgenda(SelectAgenda, IsMeeting, false);
            taskList.Children.Add(taskRows);
            taskList.Children.Add(waiting);
            taskList.Children.Add(agenda);
            completed.Content = doneRows;
            completed.Foreground = Ui.Dim;
            completed.FontFamily = Ui.Typeface;
            completed.FontSize = 12;
            completed.Margin = new Thickness(0, 9, 0, 0);
            taskList.Children.Add(completed);
            fieldTools=new FieldTools(planner, openFeeder??delegate(FeederScenario ignored){showCalculator();}, preferences);
            taskList.Children.Add(fieldTools);
            todoPanel.Children.Add(new ScrollViewer
            {
                Content = taskList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            var rail = new DockPanel();
            recoveryAction = Ui.Button("", delegate { OpenPlannerRecovery(); }, Ui.Raised, Ui.Accent);
            recoveryAction.Margin = new Thickness(0, 3, 0, 8);
            DockPanel.SetDock(recoveryAction, Dock.Top);
            rail.Children.Add(recoveryAction);
            DockPanel.SetDock(exchangeCard, Dock.Bottom);
            rail.Children.Add(exchangeCard);
            if(weather!=null)
            {
                weatherCard=new WeatherCard(preferences,weather,weatherSettings);
                DockPanel.SetDock(weatherCard,Dock.Bottom);
                rail.Children.Add(weatherCard);
            }
            railBody.Content = todoPanel;
            rail.Children.Add(railBody);
            taskCard = new Border
            {
                BorderBrush = Ui.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                Padding = new Thickness(13, 8, 13, 12), Child = rail
            };
            AutomationProperties.SetName(taskCard, "내 할 일 목록");
            Grid.SetColumn(taskCard, 3);
            Grid.SetRow(taskCard, 1);
            Children.Add(taskCard);

            leftGrip = AddGrip(GripKind.Width, "왼쪽 가장자리에서 전체 너비 조절", 0, 1, 1);
            rightGrip = AddGrip(GripKind.Width, "오른쪽 가장자리에서 전체 너비 조절", 4, 1, 1);
            AddGrip(GripKind.Tasks, "드래그해서 달력과 할 일 너비 조절", 2, 1, 1);
            topGrip = AddGrip(GripKind.Height, "위 손잡이를 드래그해서 높이 조절", 1, 0, 3);
            bottomGrip = AddGrip(GripKind.Height, "아래 손잡이를 드래그해서 높이 조절", 1, 2, 3);
            var compact = new DockPanel();
            var expand = Ui.Button("달력 펼치기",delegate {var s=preferences.Size.Copy();s.MiniMode=false;preferences.Apply(s);preferences.Save();},Ui.Raised,Ui.Accent);
            DockPanel.SetDock(expand,Dock.Right);
            compact.Children.Add(expand);
            miniText.TextWrapping=TextWrapping.Wrap;
            compact.Children.Add(miniText);
            mini.Child=compact;
            mini.Background=Ui.Surface;
            mini.Padding=new Thickness(10);
            mini.BorderBrush=Ui.Line;
            mini.BorderThickness=new Thickness(1);
            SetColumnSpan(mini,5);
            SetRowSpan(mini,3);
            Panel.SetZIndex(mini,10);
            Children.Add(mini);

            SizeChanged += delegate { FitColumns(); };
            preferences.Changed += OnPreferencesChanged;
            planner.Changed += OnDataChanged;
            cloud.Changed += OnDataChanged;
            archive.Changed += OnArchiveChanged;
            OnPreferencesChanged(this, EventArgs.Empty);
            OnDataChanged(this, EventArgs.Empty);
            PreviewMouseDown += delegate(object sender, System.Windows.Input.MouseButtonEventArgs e)
            {
                calendar.DismissEmptyEntry(e.OriginalSource as DependencyObject);
            };
        }

        internal void UpdateToday()
        {
            planner.RefreshDisplayZone();
            calendar.UpdateToday();
            exchangeCard.Tick(DateTime.UtcNow);
            if(weatherCard!=null) weatherCard.Tick(DateTimeOffset.UtcNow);
            if (agendaDay != DateTime.Today) RefreshAgenda();
            if (riskDate!=DateTime.Today) {RefreshRisk();if(lastTasks!=null) RenderTasks();}
        }

        private DateTime agendaDay;

        private void RefreshAgenda()
        {
            agendaDay = DateTime.Today;
            var first = CalendarView.Monday(agendaDay);
            var last = first.AddDays(13);
            var entries = planner.EventsBetween(first, last).Concat(cloud.Events.Where(e => e.InPeriod(first, last)))
                .Where(e => CalendarVisibility.Details(preferences.Size.Audience, e)).ToArray();
            agenda.Refresh(entries, agendaDay);
            nextMeetings.Refresh(entries, agendaDay);
        }

        private CalendarEntry[] AppointmentsBetween(DateTime first, DateTime last)
        {
            return planner.EventsBetween(first, last).Concat(cloud.Events.Where(e => e.InPeriod(first, last))).ToArray();
        }

        private CalendarEntry[] GridEntries(DateTime first, DateTime last)
        {
            var view = preferences.Size.Audience;
            gridAppointments = AppointmentsBetween(first, last);
            var datedTasks = planner.Tasks.Where(t => CalendarVisibility.Includes(view, t.Activity)).SelectMany(t => t.CalendarDates());
            return CalendarVisibility.Grid(gridAppointments, view).Concat(datedTasks.Concat(followUps).Where(e => e.InPeriod(first, last))).ToArray();
        }

        internal CalendarEntry[] SearchLocalEvents(string query)
        {
            return UnifiedSearch.LocalEvents(planner, query, calendar.VisibleFirst, calendar.VisibleLast);
        }

        private DateTime riskDate;
        private void RefreshRisk()
        {
            riskDate=DateTime.Today;
            var next=(lastTasks??new TodoEntry[0]).FirstOrDefault(t=>!t.Completed && t.Due.HasValue);
            int year;
            miniText.Text=riskDate.ToString("M월 d일 ddd")+"  ·  "+CalendarView.IsoWeek(riskDate,out year)+"W\n"+
                (next==null?"예정된 마감 없음":next.Due.Value.ToString("M/d")+"   "+next.Title);
            var risk=(lastTasks??new TodoEntry[0]).FirstOrDefault(t=>!t.Completed && t.Id!=null && t.Id.StartsWith("milestone-",StringComparison.Ordinal)
                && t.Due.HasValue && t.Due.Value.Date<=riskDate.AddDays(3));
            dueMilestone.Visibility=risk==null?Visibility.Collapsed:Visibility.Visible;
            if(risk!=null){dueMilestone.Text=FieldPlan.Countdown(risk.Due.Value,riskDate)+"  "+risk.Title;dueMilestone.ToolTip=risk.DueLabel;}
        }

        private DesignActivity DefaultActivity {get {return preferences.Size.Audience==CalendarAudience.Life?DesignActivity.Family:DesignActivity.Automatic;}}
        private void OpenEvent(CalendarEntry entry)
        {
            if(entry.IsBusyPlaceholder)return;
            if (entry.ReviewMeetingId != null)
                OpenWorkspace("회의·회신", entry.Start.Date, entry.ReviewMeetingId);
            else if (IsMeeting(entry))
                OpenWorkspace("회의록", entry.Start.Date, entry.Id);
            else EditEntry(entry);
        }

        private bool IsMeeting(CalendarEntry entry)
        {
            return !entry.IsBusyPlaceholder && CalendarVisibility.Details(CalendarAudience.Work, entry) && !entry.IsTask && (WorkClassification.ForTitle(entry.Title,entry.Category) == WorkCategory.Meeting ||
                entry.Activity == DesignActivity.CustomerMeeting || planner.Meetings.Any(m => m.EventId == entry.Id));
        }

        private void SelectAgenda(CalendarEntry entry)
        {
            calendar.SetDate(entry.Start.Date, true);
            if (entry.WeekOnly || IsMeeting(entry)) { OpenEvent(entry); return; }
            ShowDayDetails(entry.Start.Date);
        }

        internal void FocusCalendar() { calendar.FocusSelectedDay(); }

        internal void ShowOverview()
        {
            if (findRequest != null) findRequest.Cancel();
            findPhrase = null;
            detailDate = null;
            pickingTask = null;
            railBody.Content = normalRail;
        }

        private void SelectCalendarDay(DateTime day)
        {
            if (pickingTask != null) AssignTask(pickingTask, day);
            else ShowDayDetails(day);
        }

        private void AssignTask(string id, DateTime day)
        {
            try { planner.AssignWorkday(id, day); ShowOverview(); calendar.ShowNotice(day.ToString("M월 d일") + "에 작업일을 지정했습니다."); }
            catch (PlannerInputException e) { calendar.ShowNotice(e.Message); }
            catch (IOException) { calendar.ShowNotice("작업일을 저장하지 못했습니다."); }
            catch (UnauthorizedAccessException) { calendar.ShowNotice("데이터 폴더 권한을 확인하세요."); }
        }

        private void PickWorkday(TodoEntry task)
        {
            ShowOverview();
            pickingTask = task.Id;
            var pane = new StackPanel();
            var title = Ui.Text(task.Title, 15, Ui.Ink, true);
            title.TextWrapping = TextWrapping.Wrap;
            pane.Children.Add(title);
            pane.Children.Add(Ui.Text("달력에서 작업일을 선택하세요.",12,Ui.Accent));
            var picker = FormControls.Date(task.Planned);
            picker.Margin = new Thickness(0, 8, 0, 4);
            AutomationProperties.SetName(picker, "작업일");
            picker.SelectedDateChanged += delegate { if (picker.SelectedDate.HasValue) AssignTask(task.Id, picker.SelectedDate.Value); };
            pane.Children.Add(picker);
            pane.Children.Add(Ui.Button("취소", delegate { ShowOverview(); }));
            railBody.Content = pane;
        }

        private string[] ConflictTimesOn(DateTime day)
        {
            return CalendarVisibility.Overlaps(gridAppointments, day, preferences.Size.Audience);
        }

        private void ShowDayDetails(DateTime day)
        {
            if (findRequest != null) findRequest.Cancel();
            findPhrase = null;
            pickingTask = null;
            detailDate = day.Date;
            var panel = new StackPanel();
            panel.Children.Add(Ui.Button("‹ 내 할 일과 회의", delegate { ShowOverview(); }, null, Ui.Accent));
            panel.Children.Add(Ui.Text(day.ToString("M월 d일 dddd", CultureInfo.GetCultureInfo("ko-KR")), 16, Ui.Ink, true));
            var entries = calendar.EntriesOn(day);
            var conflicts = ConflictTimesOn(day);
            foreach (var interval in conflicts)
                panel.Children.Add(Ui.Text(interval + "  ·  일정 겹침", 12, Ui.NextWeekAccent, true));
            if (entries.Length == 0) panel.Children.Add(Ui.Text("등록된 일정 없음", 12, Ui.Dim));
            foreach (var entry in entries)
            {
                var current = entry;
                var item = Ui.Button("", delegate { if(!current.IsBusyPlaceholder) OpenEvent(current); });
                var time = entry.AllDay ? "" : CalendarEntry.TimeRangeOn(day, entry.Start, entry.End) + "  ";
                var title = Ui.Text(time + entry.Title, 13, Ui.Ink);
                title.TextWrapping=TextWrapping.Wrap;
                item.Content=title;
                item.HorizontalContentAlignment=HorizontalAlignment.Left;
                panel.Children.Add(item);
            }
            panel.Children.Add(Ui.Button("이 날짜에 일정 쓰기", delegate { calendar.WriteOn(day); },null,Ui.Accent));
            if (preferences.Size.Audience != CalendarAudience.Life)
            {
                var listing = archive.NamesOn(day);
                panel.Children.Add(Ui.Text((archive.ByWeek ? "이 주의 자료" : "이 날짜의 자료") + "  " + listing.Length, 14, Ui.Ink, true));
                if (listing.Length == 0) panel.Children.Add(Ui.Text("보관한 자료 없음",12,Ui.Dim));
                var folder = archive.FolderPath(day);
                foreach (var name in listing)
                {
                    var path = Path.Combine(folder,name);
                    var item = Ui.Button(name, delegate { try { ProjectDesk.RevealPath(path); } catch (Exception ex) { calendar.ShowNotice(ex.Message); } });
                    item.HorizontalContentAlignment = HorizontalAlignment.Left;
                    item.ToolTip = path;
                    panel.Children.Add(item);
                }
                panel.Children.Add(Ui.Button("이력 폴더 열기",delegate { calendar.OpenFolders(day); },null,Ui.Accent));
                panel.Children.Add(Ui.Button("파일·폴더 추가…",delegate { calendar.PickArchiveItems(day); }));
            }
            railBody.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private void OpenPlannerRecovery()
        {
            if (!planner.HasRecoveryCopies)
            {
                planner.RetryPlanner();
                calendar.ShowNotice(planner.Problem ?? "일정 파일을 다시 읽었습니다.");
                return;
            }
            if (recoveryWindow == null)
            {
                recoveryWindow = new PlannerRecoveryWindow(planner, preferences, calendar.ShowNotice);
                recoveryWindow.Closed += delegate { recoveryWindow = null; };
                recoveryWindow.Show();
            }
            if (recoveryWindow.WindowState == WindowState.Minimized) recoveryWindow.WindowState = WindowState.Normal;
            recoveryWindow.Activate();
        }

        private MeetingOptionsWindow optionsWindow;
        private DateTime optionsDay;

        private void ShowMeetingOptions(DateTime day)
        {
            if (optionsWindow != null && optionsDay != day.Date) optionsWindow.Close();
            if (optionsWindow == null)
            {
                optionsDay = day.Date;
                var window = new MeetingOptionsWindow(optionsDay, () => ReadMeetingOptions(day),
                    () => MeetingOptionsProblem(day));
                optionsWindow = window;
                var host = Window.GetWindow(this);
                if (host != null && host.IsVisible) window.Owner = host;
                window.Closed += delegate { optionsWindow = null; };
                window.Show();
            }
            if (optionsWindow.WindowState == WindowState.Minimized) optionsWindow.WindowState = WindowState.Normal;
            optionsWindow.Activate();
        }

        private string MeetingOptionsProblem(DateTime day)
        {
            if (planner.Problem != null) return "저장된 일정을 읽을 수 없습니다. 달력에서 정상 사본을 열거나 다시 읽어 주세요.";
            var first = day.AddDays(-1);
            var until = day.AddDays(MeetingOptions.Days + 1);
            if (!cloud.Feed.HasRange(first, until))
                return "이 기간의 구독 일정을 읽은 뒤 후보를 표시합니다. ICS 연결 상태를 확인하세요.";
            if (!cloud.HasGoogleRange(first, until))
                return "이 기간의 Google 일정을 불러온 뒤 후보를 표시합니다. 연결 상태를 확인하세요.";
            return null;
        }

        private DateTime[] ReadMeetingOptions(DateTime day)
        {
            var pc = planner.DisplayZone;
            var first = TimeZoneInfo.ConvertTimeFromUtc(MeetingOptions.Vietnam.InstantAt(day.Date).UtcDateTime, pc).Date;
            var last = TimeZoneInfo.ConvertTimeFromUtc(MeetingOptions.Vietnam.InstantAt(day.Date.AddDays(MeetingOptions.Days)).UtcDateTime, pc).Date;
            var entries = planner.EventsBetween(first, last).Concat(cloud.Events);
            return MeetingOptions.Find(day, MeetingClock(), preferences.Size, pc, entries);
        }

        private void ShowDeletedItems()
        {
            if (deletedWindow == null)
            {
                deletedWindow = new DeletedItemsWindow(planner, preferences);
                deletedWindow.Closed += delegate { deletedWindow = null; };
                deletedWindow.Show();
            }
            if (deletedWindow.WindowState == WindowState.Minimized) deletedWindow.WindowState = WindowState.Normal;
            deletedWindow.Activate();
        }

        private void OpenWorkspace(string name, DateTime date, string id)
        {
            if (work == null)
            {
                work = new ProjectDesk(planner, cloud, archive, assistant, d => calendar.SetDate(d,true));
                work.Closed += delegate { work = null; };
            }
            work.Open(name,date,id);
        }

        private bool MoveEntry(CalendarEntry entry, DateTime date)
        {
            if (!entry.IsLocal || entry.IsTask || entry.IsBusyPlaceholder || entry.ReviewMeetingId != null) return false;
            var old = planner.Appointment(entry.Id);
            var current = old == null ? null : planner.EventsBetween(entry.Start.Date, entry.Start.Date)
                .FirstOrDefault(item => item.Id == entry.Id && item.Start == entry.Start && item.End == entry.End && item.AllDay == entry.AllDay);
            if (current == null || !CalendarVisibility.Details(preferences.Size.Audience, current))
            {
                calendar.ShowNotice("일정이 바뀌었습니다. 달력에서 다시 선택하세요.");
                return false;
            }
            if (date.Date == current.Start.Date) return false;
            var repeating = RecurringPlan.IsRepeating(old.Repeat);
            try
            {
                var proposed = AppointmentTime.MoveTo(current, date, planner.DisplayZone);
                if (proposed == null) throw new PlannerInputException("해당 날짜에는 같은 시각으로 옮길 수 없습니다.");
                var targetDay = proposed.OccurrenceDay;
                var next = old.Copy();
                next.Day = PlannerStore.DayKey(targetDay);
                if (!String.IsNullOrEmpty(old.EndDay))
                    next.EndDay = PlannerStore.DayKey(targetDay + (PlannerStore.ParseDay(old.EndDay) - PlannerStore.ParseDay(old.Day)));
                planner.EditOccurrence(current.Id, current.OccurrenceDay, next, repeating ? RepeatScope.One : RepeatScope.All);
                calendar.SetDate(date, true);
                calendar.ShowNotice(repeating ? "이번 회차를 옮겼습니다." : "일정을 옮겼습니다.");
                return true;
            }
            catch (PlannerInputException e) { calendar.ShowNotice(e.Message); }
            catch (ArgumentOutOfRangeException) { calendar.ShowNotice("종료일이 달력 범위를 벗어납니다."); }
            catch (IOException) { calendar.ShowNotice("이동을 저장하지 못했습니다. 원래 날짜에 있습니다."); }
            catch (UnauthorizedAccessException) { calendar.ShowNotice("데이터 폴더 권한을 확인하세요."); }
            return false;
        }

        private void EditEntry(CalendarEntry entry)
        {
            if (entry.ReviewMeetingId != null)
                OpenWorkspace("회의·회신", entry.Start.Date, entry.ReviewMeetingId);
            else if (entry.IsTask)
                editor.Task(entry.Id);
            else if (entry.IsLocal)
            {
                if (!editor.Appointment(entry.Start.Date,entry.Id)) calendar.ShowNotice("일정이 바뀌었습니다. 달력에서 다시 선택하세요.");
            }
            else
                RecordDetails.Show(null, entry, preferences, planner);
        }

        internal void OpenHit(UnifiedHit hit)
        {
            if(hit.Meeting!=null) { var m=hit.Meeting; OpenWorkspace("회의록",PlannerStore.ParseDay(m.Day),m.EventId); return; }
            if(hit.FilePath!=null) { try {ProjectDesk.RevealPath(hit.FilePath);} catch(Exception e){calendar.ShowNotice(e.Message);} return; }
            if(hit.Event!=null){calendar.SetDate(hit.Event.Start.Date,true); OpenEvent(hit.Event);}
            else if(hit.Task!=null) editor.Task(hit.Task.Id);
        }

        private async void SearchRail(string query)
        {
            if (findRequest != null) findRequest.Cancel();
            findPhrase = query;
            detailDate=null;
            pickingTask=null;
            if(String.IsNullOrWhiteSpace(query)){ShowOverview();return;}
            var request = new CancellationTokenSource();
            findRequest=request;
            var view = preferences.Size.Audience == CalendarAudience.All ? CalendarAudience.Work : preferences.Size.Audience;
            var events=SearchLocalEvents(query).Concat(cloud.Events).Where(e=>CalendarVisibility.Details(view,e)).ToArray();
            var tasks=planner.Tasks.Where(t=>CalendarVisibility.Includes(view,t.Activity)).ToArray();
            var records=view==CalendarAudience.Life?new MeetingRecord[0]:planner.WorkMeetingsFor(cloud.Events);
            var rail=new DockPanel();
            var head=new DockPanel();
            var close=Ui.IconButton("\uE8BB","검색 닫기",delegate{SearchRail(null);});
            DockPanel.SetDock(close,Dock.Right);
            head.Children.Add(close);
            head.Children.Add(Ui.Text(view == CalendarAudience.Life ? "생활 일정 검색" : "내 업무 검색",16,Ui.Ink,true));
            DockPanel.SetDock(head,Dock.Top);
            rail.Children.Add(head);
            var results=new StackPanel();
            results.Children.Add(Ui.Text("검색 중…",12,Ui.Dim));
            rail.Children.Add(new ScrollViewer{Content=results,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            railBody.Content=rail;
            try {
                var found=await Task.Run(()=>UnifiedSearch.Find(events,tasks,SearchSource.All,query,request.Token,records,view==CalendarAudience.Life?null:archive.Root),request.Token);
                if(request.IsCancellationRequested || findPhrase!=query)return;
                results.Children.Clear();
                var count=Ui.Text(query+"  ·  "+found.Count+"건",12,Ui.Accent);
                count.TextWrapping=TextWrapping.Wrap;
                results.Children.Add(count);
                foreach(var h in found.Hits){
                    var hit=h;
                    var title=Ui.Text(hit.Name,13,Ui.Ink,true);
                    title.TextWrapping=TextWrapping.Wrap;
                    var caption=Ui.Text(hit.Label+" · "+hit.Location,11,Ui.Dim);
                    caption.TextTrimming=TextTrimming.CharacterEllipsis;
                    var labels=new StackPanel();
                    labels.Children.Add(title);
                    labels.Children.Add(caption);
                    var b=Ui.Button("",delegate{OpenHit(hit);});
                    b.Content=labels;
                    b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    results.Children.Add(b);
                }
                if(found.Count==0)results.Children.Add(Ui.Text("일치하는 항목이 없습니다.",12,Ui.Dim));
            }
            catch(OperationCanceledException){}
            catch(Exception e){if(!request.IsCancellationRequested)results.Children.Add(Ui.Text(e.Message,12,Ui.Warning));}
            finally{if(findRequest==request)findRequest=null;request.Dispose();}
        }

        private void OnDataChanged(object sender, EventArgs args)
        {
            if (optionsWindow != null) optionsWindow.Refresh();
            var notice = planner.Problem ?? planner.RecoveryWarning;
            recoveryAction.Visibility = planner.Problem == null ? Visibility.Collapsed : Visibility.Visible;
            recoveryAction.Content = planner.HasRecoveryCopies ? "정상 사본 보기…" : "일정 파일 다시 읽기";
            recoveryAction.ToolTip = planner.Problem;
            if (notice != shownStorageNotice && notice != null) calendar.ShowNotice(notice);
            shownStorageNotice = notice;
            if (calendar.UpdateUndo != null) calendar.UpdateUndo();
            if (!String.IsNullOrWhiteSpace(findPhrase)) SearchRail(findPhrase);
            waiting.Children.Clear();
            var pending = (preferences.Size.Audience == CalendarAudience.Life ? new MeetingRecord[0] : planner.WorkMeetingsFor(cloud.Events))
                .Where(MeetingReview.Pending).OrderBy(m => String.IsNullOrEmpty(m.CheckDay) ? "9999" : m.CheckDay).ToArray();
            if (pending.Length > 0) waiting.Children.Add(Ui.Text("후속 확인  " + pending.Length, 12, Ui.NextWeekAccent, true));
            foreach (var record in pending.Take(3))
            {
                var m = record;
                var caption = UnifiedSearch.Join(MeetingReview.Status(m), m.Owner, String.IsNullOrEmpty(m.CheckDay) ? "확인일 미정" : m.CheckDay);
                var row = new StackPanel();
                row.Children.Add(CalculatorUi.Paragraph(m.Title, 13, Ui.Ink));
                row.Children.Add(CalculatorUi.Paragraph(caption, 12, Ui.Dim));
                var b = Ui.Button("", delegate { OpenWorkspace("회의·회신", PlannerStore.ParseDay(m.Day), m.EventId); });
                b.Content = row;
                b.ToolTip = m.Question;
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                AutomationProperties.SetName(b, UnifiedSearch.Join(m.Title, caption));
                waiting.Children.Add(b);
            }
            if (pending.Length > 3)
                waiting.Children.Add(Ui.Button("업무 진척에서 전체 보기", delegate { OpenWorkspace("업무 진척", DateTime.Today, null); }, null, Ui.Accent));
            var tasksChanged = !ReferenceEquals(observedTasks, planner.Tasks);
            if (tasksChanged || localRevision != planner.Revision || !ReferenceEquals(lastGoogle, cloud.Events))
            {
                localRevision = planner.Revision;
                lastGoogle = cloud.Events;
                followUps = pending.Select(MeetingReview.CheckEntry).Where(e => e != null).ToArray();
                calendar.RefreshEvents();
                RefreshAgenda();
            }
            if (detailDate.HasValue) ShowDayDetails(detailDate.Value);
            if (!tasksChanged) return;
            observedTasks=planner.Tasks;
            lastTasks=observedTasks.Where(t=>CalendarVisibility.Includes(preferences.Size.Audience,t.Activity)).ToArray();
            RefreshRisk();
            RenderTasks();
        }

        private void RenderTasks()
        {
            var active = lastTasks.Where(item => !item.Completed).ToArray();
            var done = lastTasks.Where(item => item.Completed).ToArray();
            taskStatus.Text = active.Length > 0 ? active.Length + "개" : "";
            taskRows.Children.Clear();
            doneRows.Children.Clear();
            if (active.Length == 0) taskRows.Children.Add(Ui.Text("남은 할 일 없음", 11, Ui.Faint));
            foreach (var task in active) taskRows.Children.Add(TaskRow(task));
            foreach (var task in done) doneRows.Children.Add(TaskRow(task));
            completed.Header = "완료한 항목 " + done.Length;
            completed.Visibility = done.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        // Puts a focus block for the task into the earliest free working slot before its deadline.
        private void Block(TodoEntry task, int hours)
        {
            DateTime? deadline = null;
            if (task.Due.HasValue)
                deadline = task.WeekOnly ? CalendarView.Monday(task.Due.Value).AddDays(7) :
                    task.Due.Value.Date + (task.DueTime ?? TimeSpan.FromDays(1));
            var now = currentTime();
            var last = deadline ?? now.Date.AddDays(15);
            var length = TimeSpan.FromHours(hours);
            DateTime? slot = null;
            // Expand recurring meetings only over the part of the calendar we are actually searching.
            for (var first = now; first < last && !slot.HasValue; first = first.Date.AddDays(14))
            {
                var edge = last - first > TimeSpan.FromDays(15) ? first.Date.AddDays(15) : last;
                var events = planner.EventsBetween(first, edge).Concat(cloud.Events);
                slot = FreeTime.Find(events, first, length, edge, preferences.Size);
                if (edge == last) break;
            }
            if (!slot.HasValue)
            {
                calendar.ShowNotice(deadline.HasValue ? "마감 전까지 빈 " + hours + "시간이 없어요. 일정을 직접 잡아 주세요." :
                    "2주 안에 빈 " + hours + "시간이 없어요.");
                return;
            }
            var start = slot.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
            var end = slot.Value.AddHours(hours).ToString("HH:mm", CultureInfo.InvariantCulture);
            try
            {
                planner.Save(new PlannerAppointment
                {
                    Day = PlannerStore.DayKey(slot.Value), StartsAt = start, EndsAt = end, Title = "집중 · " + task.Title,
                    Category = WorkCategory.Schedule, Activity = task.Activity, Notes = "할 일 시간 블록"
                });
                calendar.ShowNotice(slot.Value.ToString("M/d", CultureInfo.InvariantCulture) + "(" + AssistantContext.Weekday(slot.Value) + ") " +
                    start + "~" + end + "에 '" + task.Title + "' 시간을 잡았어요.");
            }
            catch (PlannerInputException e) { calendar.ShowNotice(e.Message); }
            catch (IOException) { calendar.ShowNotice("시간 블록을 저장하지 못했어요."); }
            catch (UnauthorizedAccessException) { calendar.ShowNotice("시간 블록을 저장하지 못했어요."); }
        }

        private void OnArchiveChanged(object sender, EventArgs args)
        {
            Action refresh = delegate { calendar.RefreshFolders(); if(detailDate.HasValue) ShowDayDetails(detailDate.Value); };
            if (Dispatcher.CheckAccess()) refresh();
            else if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(refresh);
        }

        private UIElement TaskRow(TodoEntry task)
        {
            var content = new DockPanel { LastChildFill = true };
            var check = new CheckBox
            {
                IsChecked = task.Completed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 5, 0)
            };
            AutomationProperties.SetName(check, task.Title + " 완료");
            check.Click += delegate
            {
                try { planner.SetDone(task.Id, check.IsChecked == true); }
                catch (PlannerInputException e) { calendar.ShowNotice(e.Message); check.IsChecked = task.Completed; }
                catch (IOException) { calendar.ShowNotice("할 일 상태를 저장하지 못했어요."); check.IsChecked = task.Completed; }
                catch (UnauthorizedAccessException) { calendar.ShowNotice("할 일 상태를 저장하지 못했어요."); check.IsChecked = task.Completed; }
            };
            DockPanel.SetDock(check, Dock.Left);
            content.Children.Add(check);
            if (!task.Completed)
            {
                var date = Ui.Button("날짜 지정",delegate { PickWorkday(task); },null,Ui.Dim);
                date.FontSize=11;
                date.Padding=new Thickness(3,2,3,2);
                date.VerticalAlignment=VerticalAlignment.Center;
                AutomationProperties.SetName(date, task.Title + " 작업일 지정");
                DockPanel.SetDock(date,Dock.Right);
                content.Children.Add(date);
            }
            var button = Ui.Button("", delegate { }, null, Ui.Ink);
            button.Padding = new Thickness(5, 5, 4, 6);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var labels = new StackPanel();
            var subtitle = UnifiedSearch.Join(task.Category == WorkCategory.NextWeekTask ? task.CategoryLabel : "",
                WorkClassification.ActivityLabel(task.Activity));
            if (subtitle.Length > 0)
                labels.Children.Add(Ui.Text(subtitle, 10, Ui.ActivityAccent(task.Activity, Ui.CategoryAccent(task.Category)), true));
            var name = Ui.Text(task.Title, textSize + 2, task.Completed ? Ui.Dim : Ui.Ink, true);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            if (task.Completed) name.TextDecorations = TextDecorations.Strikethrough;
            labels.Children.Add(name);
            if (task.Planned.HasValue || task.Due.HasValue)
            {
                var when = UnifiedSearch.Join(task.Planned.HasValue ? "작업 " + task.Planned.Value.ToString("M/d") : "", task.DueLabel);
                var due = Ui.Text(when, 11, task.Due < DateTime.Today && !task.Completed ? Ui.Warning : Ui.Dim);
                due.Margin = new Thickness(0, 3, 0, 0);
                labels.Children.Add(due);
            }
            button.Content = labels;
            button.ToolTip = task.Title;
            AutomationProperties.SetName(button, task.Title + " 수정");
            var actions = Ui.Menu();
            actions.Items.Add(Ui.MenuAction("마감일·메모 수정", delegate { editor.Task(task.Id); }));
            if (!task.Completed)
            {
                actions.Items.Add(Ui.MenuAction("작업일 지정…",delegate { PickWorkday(task); }));
                calendar.EnableTaskDrag(button,task.Id);
                actions.Items.Add(Ui.MenuAction("빈 시간에 1시간 잡기", delegate { Block(task, 1); }));
                actions.Items.Add(Ui.MenuAction("빈 시간에 2시간 잡기", delegate { Block(task, 2); }));
            }
            button.ContextMenu = actions;
            button.Click += delegate
            {
                InlineEntry input = null;
                input = new InlineEntry(task.Title + " 제목 수정", "", task.Title, 27,
                    text => planner.RenameTask(task.Id, text), delegate
                    {
                        content.Children.Remove(input);
                        if (!content.Children.Contains(button)) content.Children.Add(button);
                    });
                content.Children.Remove(button);
                content.Children.Add(input);
                input.Begin();
            };
            content.Children.Add(button);
            return new Border
            {
                BorderBrush = Ui.CalendarGrid, BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(1, 2, 1, 3), Child = content
            };
        }

        // Drag this to put the calendar anywhere, on any monitor; 화면 배치 corners put it back in a corner.
        private Thumb MoveHandle()
        {
            const string label = "달력 위치 옮기기";
            var handle = new Thumb { Width = 32, Height = 32, Cursor = Cursors.SizeAll,
                ToolTip = "끌어서 달력 옮기기 · 다른 모니터로도 옮길 수 있어요" };
            AutomationProperties.SetName(handle, label);
            var shell = new FrameworkElementFactory(typeof(Border), "MoveShell");
            shell.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            shell.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            var icon = new FrameworkElementFactory(typeof(TextBlock));
            icon.SetValue(TextBlock.TextProperty, "\uE7C2");
            icon.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
            icon.SetValue(TextBlock.FontSizeProperty, 15.0);
            icon.SetValue(TextBlock.ForegroundProperty, Ui.Dim);
            icon.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            shell.AppendChild(icon);
            var template = new ControlTemplate(typeof(Thumb)) { VisualTree = shell };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, Ui.Hover, "MoveShell"));
            template.Triggers.Add(hover);
            handle.Template = template;

            HwndSource source = null;
            DesktopSize before = null;
            var start = new NativeMethods.Point();
            var origin = new NativeMethods.Rect();
            handle.DragStarted += delegate
            {
                source = PresentationSource.FromVisual(this) as HwndSource;
                if (source == null || !NativeMethods.GetCursorPos(out start) || !NativeMethods.GetWindowRect(source.Handle, out origin))
                {
                    source = null;
                    return;
                }
                before = preferences.Size;
            };
            handle.DragDelta += delegate
            {
                if (source == null || before == null) return;
                NativeMethods.Point now;
                if (!NativeMethods.GetCursorPos(out now)) return;
                var monitor = NativeMethods.MonitorAt(now);
                if (monitor == null) return;
                var scale = Math.Max(96u, NativeMethods.GetDpiForWindow(source.Handle)) / 96.0;
                var next = preferences.Size.Copy();
                next.FreePosition = true;
                next.Monitor = monitor.Device;
                next.Left = Math.Round((origin.Left + now.X - start.X - monitor.Work.Left) / scale);
                next.Top = Math.Round((origin.Top + now.Y - start.Y - monitor.Work.Top) / scale);
                preferences.Apply(next);
            };
            handle.DragCompleted += delegate(object sender, DragCompletedEventArgs e)
            {
                if (before != null)
                {
                    if (e.Canceled) preferences.Apply(before);
                    else if (!preferences.Save()) calendar.ShowNotice("달력 위치를 저장하지 못했어요.");
                }
                before = null;
                source = null;
            };
            return handle;
        }

        private Thumb AddGrip(GripKind kind, string label, int column, int row, int span)
        {
            var horizontal = kind == GripKind.Height;
            var grip = new Thumb { Cursor = horizontal ? Cursors.SizeNS : Cursors.SizeWE, ToolTip = label };
            AutomationProperties.SetName(grip, label);
            var shell = new FrameworkElementFactory(typeof(Border));
            shell.SetValue(Border.BackgroundProperty, Ui.ResizeTrack);
            var mark = new FrameworkElementFactory(typeof(Border));
            mark.SetValue(Border.BackgroundProperty, Ui.Faint);
            mark.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            mark.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            mark.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            mark.SetValue(FrameworkElement.WidthProperty, horizontal ? 42.0 : 3.0);
            mark.SetValue(FrameworkElement.HeightProperty, horizontal ? 3.0 : 39.0);
            shell.AppendChild(mark);
            grip.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = shell };
            Grid.SetColumn(grip, column);
            Grid.SetRow(grip, row);
            Grid.SetColumnSpan(grip, span);
            Children.Add(grip);

            Point initial = new Point();
            var width = 0.0;
            var height = 0.0;
            var right = 0.0;
            var proposedWidth = 0.0;
            var scale = new Matrix();
            DesktopSize before = null;
            grip.DragStarted += delegate
            {
                initial = PointToScreen(Mouse.GetPosition(this));
                width = ActualWidth;
                proposedWidth = width;
                height = ActualHeight;
                right = taskColumn.ActualWidth;
                before = preferences.Size;
                scale = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
            };
            grip.DragDelta += delegate
            {
                if (before == null) return;
                var delta = scale.Transform(PointToScreen(Mouse.GetPosition(this)) - initial);
                if (kind == GripKind.Width)
                {
                    // Change the width at release so its edge keeps the drag capture.
                    proposedWidth = Math.Max(DesktopLayout.MinWidth(SystemParameters.WorkArea),
                        width + (DesktopLayout.AnchoredLeft(before) ? delta.X : -delta.X));
                    return;
                }
                var newHeight = horizontal ? Math.Max(DesktopLayout.MinHeight(SystemParameters.WorkArea),
                    height + (DesktopLayout.AnchoredBottom(before) ? -delta.Y : delta.Y)) : before.Height;
                var newTasks = kind == GripKind.Tasks ? DesktopLayout.TaskWidth(ActualWidth,
                    Math.Max(DesktopLayout.MinTaskWidth(ActualWidth), right - delta.X)) : before.TasksWidth;
                preferences.Resize(before.Width, newHeight, newTasks);
            };
            grip.DragCompleted += delegate(object sender, DragCompletedEventArgs e)
            {
                if (before != null)
                {
                    if (e.Canceled) preferences.Resize(before.Width, before.Height, before.TasksWidth);
                    else
                    {
                        if (kind == GripKind.Width && Math.Abs(proposedWidth - width) >= 1)
                            preferences.Resize(proposedWidth, before.Height, before.TasksWidth);
                        if (!preferences.Save()) calendar.ShowNotice("화면 크기를 저장하지 못했어요.");
                    }
                }
                before = null;
            };
            return grip;
        }

        private void OnPreferencesChanged(object sender, EventArgs args)
        {
            if (optionsWindow != null) optionsWindow.Refresh();
            var size = preferences.Size;
            if(currentAudience!=size.Audience)
            {currentAudience=size.Audience;observedTasks=null;ShowOverview();OnDataChanged(this,EventArgs.Empty);}
            nextMeetings.Visibility = fieldTools.Visibility = size.Audience == CalendarAudience.Life ? Visibility.Collapsed : Visibility.Visible;
            mini.Visibility=size.MiniMode?Visibility.Visible:Visibility.Collapsed;
            calendar.Visibility=taskCard.Visibility=size.MiniMode?Visibility.Collapsed:Visibility.Visible;
            archive.ByWeek = size.FolderByWeek;
            archive.LinkImports = size.LinkArchive;
            calendar.ApplyRange(size);
            if (detailDate.HasValue) ShowDayDetails(detailDate.Value);
            var atLeft = DesktopLayout.AnchoredLeft(size);
            var atBottom = DesktopLayout.AnchoredBottom(size);
            leftEdge.Width = new GridLength(atLeft ? 0 : DesktopLayout.EdgeGrip);
            rightEdge.Width = new GridLength(atLeft ? DesktopLayout.EdgeGrip : 0);
            topEdge.Height = new GridLength(atBottom ? DesktopLayout.EdgeGrip : 0);
            bottomEdge.Height = new GridLength(atBottom ? 0 : DesktopLayout.EdgeGrip);
            leftGrip.Visibility = atLeft ? Visibility.Collapsed : Visibility.Visible;
            rightGrip.Visibility = atLeft ? Visibility.Visible : Visibility.Collapsed;
            topGrip.Visibility = atBottom ? Visibility.Visible : Visibility.Collapsed;
            bottomGrip.Visibility = atBottom ? Visibility.Collapsed : Visibility.Visible;
            FitColumns();

            if (transparency != size.EffectiveTransparency)
            {
                transparency = size.EffectiveTransparency;
                var brush = Ui.PanelAt(transparency);
                calendar.Background = brush;
                taskCard.Background = brush;
            }
            if (textSize != size.EventTextSize)
            {
                textSize = size.EventTextSize;
                calendar.SetEventTextSize(textSize);
                if (lastTasks != null) RenderTasks();
            }
        }

        private void FitColumns()
        {
            var width = ActualWidth > 0 ? ActualWidth : DesktopLayout.Dashboard(SystemParameters.WorkArea, preferences.Size).Width;
            taskColumn.Width = new GridLength(DesktopLayout.TaskWidth(width, preferences.Size.TasksWidth));
        }

        public void Dispose()
        {
            if(findRequest!=null)findRequest.Cancel();
            if (optionsWindow != null) optionsWindow.Close();
            if (deletedWindow != null) deletedWindow.Close();
            if (recoveryWindow != null) recoveryWindow.Close();
            exchangeCard.Dispose();
            if(weatherCard!=null)weatherCard.Dispose();
            preferences.Changed -= OnPreferencesChanged;
            planner.Changed -= OnDataChanged;
            cloud.Changed -= OnDataChanged;
            archive.Changed -= OnArchiveChanged;
        }
    }
}
