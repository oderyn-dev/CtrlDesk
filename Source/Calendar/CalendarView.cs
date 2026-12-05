using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace CtrlDesk
{
    internal sealed partial class CalendarView : Border
    {
        private static readonly string[] Weekdays = { "월", "화", "수", "목", "금", "토", "일" };
        private readonly Action<DateTime> openMonth;
        private readonly Action<DateTime> openDetailedEditor;
        private readonly Action<DateTime, string> saveQuickEvent;
        private readonly Action<CalendarEntry> openEvent;
        private readonly DesktopPreferences preferences;
        private readonly FolderArchive archive;
        private const double WeekWidth = 30;
        private readonly Button rangeButton, previousPage, nextPage, todayButton;
        private readonly Action showAppearance;
        private readonly Action<string,string> renameMemo;
        private readonly Action<string,string> setColor;
        private DateTime anchor = DateTime.Today;
        private DesktopSize rangeSettings;
        private readonly DispatcherTimer dragHold = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.3) };
        private bool dropReady;
        private Border dropHint;
        private string dropCaption;
        private bool dropConflict;
        private readonly Grid head;
        private readonly DockPanel tools;
        private readonly StackPanel actions, navigation;
        private readonly UniformGrid weekdays;
        private readonly UniformGrid weekNumbers;
        private readonly TextBlock monthTitle;
        private readonly Button monthButton;
        private readonly TextBlock selection;
        private readonly TextBlock rangeFooter = Ui.Text("", 11, Ui.Dim);
        private readonly UniformGrid dates;
        private readonly Dictionary<DateTime, Border> cells = new Dictionary<DateTime, Border>();
        private readonly Dictionary<DateTime, StackPanel> previews = new Dictionary<DateTime, StackPanel>();
        private readonly Dictionary<DateTime, string[]> folders = new Dictionary<DateTime, string[]>();
        private InlineEntry quickEntry;
        private bool renderAfterEntry;
        private DateTime quickDay;
        private Border dropTarget;
        private IDataObject dragData;
        private bool dragHasItems;
        private int importsInProgress;
        private DateTime feedbackDay;
        private string folderFeedback;
        private string folderFeedbackDetail;
        private string notice;
        private CalendarEntry[] events = new CalendarEntry[0];
        internal Func<DateTime, DateTime, CalendarEntry[]> ReadRange;
        internal Func<DateTime, DateTime, CalendarEntry[]> ReadAppointments;
        internal Func<TimeZoneInfo> ReadDisplayZone = () => TimeZoneInfo.Local;
        private string zoneDraft;
        internal void PreviewZone(string line, DateTime day, bool inCell = true)
        {
            var draft = QuickPlan.ZonedDraft(line, day, inCell);
            var text = draft == null ? null : AppointmentTime.Dual(draft.Start, draft.End, draft.TimeZoneId);
            if (zoneDraft == text) return;
            zoneDraft = text;
            UpdateFooter();
        }
        internal DateTime VisibleFirst { get; private set; }
        internal DateTime VisibleLast { get; private set; }
        private bool rangeLoaded;

        internal void RefreshEvents()
        {
            rangeLoaded = false;
            RefreshGrid();
        }

        private void LoadPeriod(DateTime first, DateTime last)
        {
            if (rangeLoaded && first == VisibleFirst && last == VisibleLast) return;
            VisibleFirst = first;
            VisibleLast = last;
            if (ReadRange != null) events = ReadRange(first, last);
            rangeLoaded = true;
        }
        private DateTime today = DateTime.Today;
        private DateTime month;
        private int rowCapacity = 3;
        private int eventTextSize;
        internal Action<DateTime> OpenMeetingOptions;
        internal Func<DateTime, string[]> ConflictTimesOn;
        internal Action<CalendarEntry, bool> SetEventExclusion;
        private double DayBarHeight { get { return Math.Max(29, eventTextSize + 17); } }
        private double EventHeight { get { return eventTextSize + 10; } }
        internal DateTime SelectedDay { get; private set; }

        internal CalendarView(Action<DateTime> openMonth, Action<DateTime> openDetailedEditor,
            Action<DateTime, string> saveQuickEvent, Action<CalendarEntry> openEvent,
            Action<string> search, Action showAppearance, Action showCalculator, DesktopPreferences preferences, FolderArchive archive,
            Action<string,string> renameMemo = null, AiAssistant ai = null, Action<string,string> setColor = null)
        {
            this.openMonth = openMonth;
            this.openDetailedEditor = openDetailedEditor;
            this.saveQuickEvent = saveQuickEvent;
            this.openEvent = openEvent;
            this.preferences = preferences;
            this.showAppearance = showAppearance;
            this.renameMemo = renameMemo;
            this.setColor = setColor;
            rangeSettings = preferences.Size;
            this.archive = archive;
            eventTextSize = preferences.Size.EventTextSize;
            month = FirstOfMonth(today);
            SelectedDay = today;
            Background = Ui.Panel;
            BorderBrush = Ui.Line;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(5);
            Padding = new Thickness(13, 8, 13, 4);
            UseLayoutRounding = true;
            AutomationProperties.SetName(this, "업무 월간 달력");

            var layout = new DockPanel { LastChildFill = true };
            head = new Grid { Margin = new Thickness(1, 2, 0, 7) };
            head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            actions.Children.Add(Ui.IconButton("\uE710", "선택한 날짜에 일정 추가", delegate { BeginQuickEntry(SelectedDay); }));
            actions.Children.Add(Ui.IconButton("\uE721", "일정·할 일 검색", delegate { search(null); }));
            actions.Children.Add(Ui.IconButton("\uE713", "화면 설정", delegate { showAppearance(); }));
            Grid.SetColumn(actions, 3);
            head.Children.Add(actions);

            navigation = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            previousPage = Arrow("‹", "이전 달", -1);
            navigation.Children.Add(previousPage);
            todayButton = Ui.Button("", delegate { ShowToday(); }, Ui.Raised, Ui.Accent);
            todayButton.Margin = new Thickness(3, 0, 3, 0);
            todayButton.Padding = new Thickness(7, 2, 7, 2);
            todayButton.Height = 31;
            navigation.Children.Add(todayButton);
            nextPage = Arrow("›", "다음 달", 1);
            navigation.Children.Add(nextPage);
            navigation.Children.Add(ToolbarDivider());
            head.Children.Add(navigation);
            monthTitle = Ui.Text("", 27, Ui.Ink, true);
            monthTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            var monthCaption = new StackPanel { Orientation = Orientation.Horizontal };
            monthCaption.Children.Add(monthTitle);
            var chevron = Ui.Icon("\uE70D", 10, Ui.Dim);
            chevron.Margin = new Thickness(7, 3, 0, 0);
            monthCaption.Children.Add(chevron);
            monthButton = Ui.Button("", delegate { ChooseMonth(); });
            monthButton.Padding = new Thickness(2, 0, 5, 0);
            monthButton.HorizontalAlignment = HorizontalAlignment.Left;
            monthButton.Content = new Viewbox { Child = monthCaption, StretchDirection = StretchDirection.DownOnly };
            monthButton.ToolTip = "연도와 월 선택";
            AutomationProperties.SetName(monthButton, "연도와 월 선택");
            head.Children.Add(monthButton);
            tools = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
            var calculator = Ui.Button("계산기", delegate { showCalculator(); }, Ui.Raised);
            calculator.Height = 31;
            calculator.Margin = new Thickness(6, 0, 0, 0);
            calculator.FontSize = 12;
            calculator.ToolTip = "전장 부하 산정 · 전압강하 · 케이블 선정 · SQ/AWG";
            AutomationProperties.SetName(calculator, "전장 계산기 열기");
            DockPanel.SetDock(calculator, Dock.Right);
            tools.Children.Add(calculator);
            tools.Children.Add(new QueryBar(ai,query=>{if(InlineSearch!=null)InlineSearch(query);else search(query);}));
            head.Children.Add(tools);
            head.SizeChanged += delegate { FitHeader(); };
            DockPanel.SetDock(head, Dock.Top);
            layout.Children.Add(head);

            weekdays = new UniformGrid { Columns = 7, Height = 27 };
            for (var day = 0; day < Weekdays.Length; day++)
            {
                var label = Ui.Text(Weekdays[day], 12, day == 6 ? Ui.Sunday : day == 5 ? Ui.CloudAccent : Ui.Dim, true);
                label.Margin = new Thickness(9, 0, 0, 0);
                weekdays.Children.Add(label);
            }
            var weekHeader = Ui.Text("W", 11, Ui.Dim, true);
            weekHeader.ToolTip = "ISO 주차 · 월요일 시작";
            weekHeader.HorizontalAlignment = HorizontalAlignment.Center;
            // Both header and body share the same enclosing border and column widths.
            var monthGrid = new Grid();
            monthGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(WeekWidth) });
            monthGrid.ColumnDefinitions.Add(new ColumnDefinition());
            monthGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            monthGrid.RowDefinitions.Add(new RowDefinition());
            monthGrid.Children.Add(new Border { Child = weekHeader, BorderBrush = Ui.CalendarGrid, BorderThickness = new Thickness(0, 0, 1, 1) });
            var weekFrame = new Border { Child = weekdays, BorderBrush = Ui.CalendarGrid, BorderThickness = new Thickness(0, 0, 0, 1) };
            Grid.SetColumn(weekFrame, 1);
            monthGrid.Children.Add(weekFrame);

            selection = Ui.Text("", 12, Ui.Dim);
            selection.Height = 28;
            selection.Margin = new Thickness(2, 2, 0, 0);
            selection.TextTrimming = TextTrimming.CharacterEllipsis;
            var footer = new DockPanel();
            rangeButton = Ui.Button("월간 ▾", delegate { ChooseRange(); }, null, Ui.Accent);
            rangeButton.Padding = new Thickness(6,1,4,1);
            AutomationProperties.SetName(rangeButton, "달력 표시 범위 선택");
            rangeButton.ToolTip = "월간 · 앞뒤 주 수 · 주 · 일 · 목록";
            navigation.Children.Insert(3,rangeButton);
            rangeFooter.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(rangeFooter, Dock.Right);
            footer.Children.Add(rangeFooter);
            footer.Children.Add(selection);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);

            dates = new UniformGrid { Columns = 7, Rows = 1 };
            weekNumbers = new UniformGrid { Columns = 1, Rows = 1 };
            Grid.SetRow(weekNumbers, 1);
            monthGrid.Children.Add(weekNumbers);
            Grid.SetRow(dates, 1);
            Grid.SetColumn(dates, 1);
            monthGrid.Children.Add(dates);
            dates.SizeChanged += delegate
            {
                if (FitRows()) RefreshGrid();
            };
            calendarGrid = new Border
            {
                BorderBrush = Ui.CalendarGrid, BorderThickness = new Thickness(1, 1, 0, 0), Child = monthGrid
            };
            var holder = new Grid();
            holder.Children.Add(calendarGrid);
            holder.Children.Add(alternate);
            layout.Children.Add(holder);
            Child = layout;
            dragHold.Tick += delegate
            {
                dragHold.Stop();
                if (dropTarget == null) return;
                dropReady = true;
                PaintCell(dropTarget);
                UpdateFooter();
            };
            Unloaded += delegate { SetDropTarget(null); };
            ResizeText();
            FitHeader();
            Render();
        }

        internal void AddMoveHandle(UIElement handle)
        {
            actions.Children.Insert(0, handle);
        }

        private void FitHeader()
        {
            var width = head.ActualWidth;
            var wide = width >= 840;
            var compact = width > 0 && width < 525;
            UpdateTodayCaption(wide);
            Grid.SetColumn(navigation, compact ? 0 : 2);
            Grid.SetRow(navigation, compact ? 1 : 0);
            Grid.SetColumnSpan(monthButton, wide ? 1 : 2);
            monthButton.MaxWidth = compact ? Math.Max(1, width - actions.DesiredSize.Width - 8) : Double.PositiveInfinity;
            Grid.SetColumn(tools, wide || compact ? 1 : 0);
            Grid.SetColumnSpan(tools, wide ? 1 : compact ? 3 : 4);
            Grid.SetRow(tools, wide ? 0 : 1);
            tools.MaxWidth = wide ? 380 : Double.PositiveInfinity;
            tools.HorizontalAlignment = HorizontalAlignment.Stretch;
            tools.Margin = wide ? new Thickness(12, 0, 14, 0) : new Thickness(compact ? 6 : 0, 3, 0, 1);
            if (weekdays != null)
                for (var i = 0; i < Weekdays.Length; i++)
                    ((TextBlock)weekdays.Children[i]).Text = Weekdays[i] + (width >= 660 ? "요일" : "");
        }

        private void UpdateTodayCaption(bool wide)
        {
            int year;
            var week = IsoWeek(today, out year) + "W";
            var full = "오늘 " + today.ToString("M월 d일", CultureInfo.InvariantCulture) + " (" +
                Weekdays[((int)today.DayOfWeek + 6) % 7] + ") · " + week;
            todayButton.Content = wide ? full : "오늘 " + today.ToString("M.d", CultureInfo.InvariantCulture) + " · " + week;
            AutomationProperties.SetName(todayButton, full + "로 이동");
            todayButton.ToolTip = full + "로 이동";
        }

        private static Border ToolbarDivider()
        {
            return new Border { Width = 1, Height = 18, Background = Ui.Line, Margin = new Thickness(6, 0, 6, 0) };
        }

        private void ChooseMonth()
        {
            var year = month.Year;
            var popup = new Popup { PlacementTarget = monthButton, Placement = PlacementMode.Bottom,
                StaysOpen = false, AllowsTransparency = true, VerticalOffset = 3 };
            var body = new StackPanel();
            var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            var caption = Ui.Text("", 15, Ui.Ink, true);
            caption.TextAlignment = TextAlignment.Center;
            var months = new UniformGrid { Columns = 4, Rows = 3 };
            Action refresh = delegate
            {
                caption.Text = year + "년";
                months.Children.Clear();
                for (var index = 1; index <= 12; index++)
                {
                    var target = index;
                    var selected = year == month.Year && target == month.Month;
                    var choose = Ui.Button(target + "월", delegate
                    {
                        popup.IsOpen = false;
                        SetDate(new DateTime(year, target, Math.Min(SelectedDay.Day, DateTime.DaysInMonth(year, target))), true);
                    }, selected ? Ui.Accent : Ui.Raised, selected ? Ui.AccentInk : Ui.Ink);
                    choose.Margin = new Thickness(2);
                    AutomationProperties.SetName(choose, year + "년 " + target + "월로 이동");
                    months.Children.Add(choose);
                }
            };
            var back = Ui.IconButton("\uE76B", "이전 연도", delegate { if (year > 1900) year--; refresh(); });
            var next = Ui.IconButton("\uE76C", "다음 연도", delegate { if (year < 9997) year++; refresh(); });
            DockPanel.SetDock(back, Dock.Left);
            DockPanel.SetDock(next, Dock.Right);
            heading.Children.Add(back);
            heading.Children.Add(next);
            heading.Children.Add(caption);
            body.Children.Add(heading);
            body.Children.Add(months);
            popup.Child = new Border { Width = 250, Child = body, Background = Ui.Surface, BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1), Padding = new Thickness(9), CornerRadius = new CornerRadius(8) };
            body.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; popup.IsOpen = false; monthButton.Focus(); }
            };
            refresh();
            popup.IsOpen = true;
            ((Button)months.Children[month.Month - 1]).Focus();
        }

        internal void SetEventTextSize(int size)
        {
            if (size == eventTextSize) return;
            eventTextSize = size;
            ResizeText();
            FitRows();
            RefreshGrid();
        }

        private void ResizeText()
        {
            monthTitle.FontSize = Math.Min(32, eventTextSize + 17);
            monthTitle.MinHeight = 43;
            foreach (TextBlock label in weekdays.Children)
                label.FontSize = Math.Min(16, eventTextSize + 1);
        }

        private bool FitRows()
        {
            if (dates.ActualHeight <= 0) return false;
            var available = Math.Max(1, (int)Math.Floor((dates.ActualHeight / dates.Rows - DayBarHeight - 8) / (EventHeight + 2)));
            if (available == rowCapacity) return false;
            rowCapacity = available;
            return true;
        }

        internal void SetEvents(CalendarEntry[] next)
        {
            if (ReferenceEquals(events, next)) return;
            events = next;
            RefreshGrid();
        }

        internal void UpdateToday()
        {
            var current = DateTime.Today;
            if (current == today) return;
            var wasSelected = SelectedDay == today;
            today = current;
            if (wasSelected && quickEntry == null) SetDate(today, true);
            RefreshGrid();
        }

        internal void ShowToday()
        {
            UpdateToday();
            SetDate(today, true);
        }

        internal void WriteOn(DateTime day) { BeginQuickEntry(day); }

        internal void RefreshFolders() { RefreshGrid(); }

        internal void ShowNotice(string message)
        {
            notice = message;
            RenderSelection();
        }

        private void SaveInline(DateTime day, string line)
        {
            var draft = QuickPlan.ZonedDraft(line, day, true);
            saveQuickEvent(day, line);
            if (draft == null) return;
            var shown = AppointmentTime.Project(draft, ReadDisplayZone());
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
            {
                if (SelectedDay != day) return;
                SetDate(shown.Start.Date, true);
                ShowNotice("저장 · " + AppointmentTime.Dual(shown));
                if (rangeSettings.DetailView == null) FocusSelectedDay();
            }));
        }

        private void BeginQuickEntry(DateTime day, string initial = null, Action<string> commit = null)
        {
            SetDate(day);
            if(rangeSettings.DetailView!=null)
            {
                if(rangeSettings.DetailView!="일")ChooseView("일");
                if(initial==null && commit==null && dayInput!=null){dayInput.Begin();return;}
                var parent=dayInput==null?null:dayInput.Parent as Panel;
                if(parent!=null)
                {
                    var at=parent.Children.IndexOf(dayInput);
                    parent.Children.RemoveAt(at);
                    dayInput=new InlineEntry(PlannerStore.DayKey(day)+" 일정 입력","09:30 회의 또는 메모",initial??"",30,
                        commit??(line=>SaveInline(day,line)), onInput: text => PreviewZone(text, day));
                    parent.Children.Insert(at,dayInput);
                    dayInput.Begin();
                }
                return;
            }
            if (initial == null && quickEntry != null && quickDay == day)
            {
                quickEntry.Begin();
                return;
            }
            FinishQuickEntry();
            StackPanel host;
            if (!previews.TryGetValue(day, out host)) return;
            quickDay = day;
            InlineEntry entry = null;
            entry = new InlineEntry(PlannerStore.DayKey(day) + " 일정 입력", "09:30 회의 또는 메모", initial ?? "", 25,
                commit ?? (text => SaveInline(day, text)),
                delegate { if (quickEntry == entry) FinishQuickEntry(); },
                returnFocus: delegate { if (SelectedDay == day && quickEntry == null) FocusSelectedDay(); },
                help: "Enter 저장 · Esc 취소 · 예: [서울] 00:30 고객 회의",
                onInput: line => PreviewZone(line, day), errorChanged: UpdateFooter);
            quickEntry = entry;
            quickEntry.Margin = new Thickness(0, 0, 0, 2);
            host.Children.Insert(0, quickEntry);
            quickEntry.Begin();
        }

        // A click anywhere outside an untouched date entry closes it, so the placeholder does not linger.
        internal void DismissEmptyEntry(DependencyObject source)
        {
            if (quickEntry == null || !quickEntry.IsEmpty) return;
            var visual = source as Visual;
            if (visual != null && quickEntry.IsAncestorOf(visual)) return;
            FinishQuickEntry();
        }

        private void FinishQuickEntry()
        {
            if (quickEntry == null) return;
            var finished = quickEntry;
            quickEntry = null;
            zoneDraft = null;
            finished.CloseKeyboard(false);
            var parent = finished.Parent as Panel;
            if (parent != null) parent.Children.Remove(finished);
            if (renderAfterEntry) Render();
        }

        private Button Arrow(string glyph, string label, int direction)
        {
            var arrow = Ui.Button(glyph, delegate {
                var value = rangeSettings.DetailView == "일" ? SelectedDay.AddDays(direction) :
                    rangeSettings.WeekView || rangeSettings.DetailView != null ? SelectedDay.AddDays(7 * direction) : SelectedDay.AddMonths(direction);
                SetDate(value, true);
            });
            arrow.Width = 29;
            arrow.Height = 31;
            arrow.FontSize = 20;
            arrow.Padding = new Thickness(0, 0, 0, 2);
            arrow.ToolTip = label;
            AutomationProperties.SetName(arrow, label);
            return arrow;
        }

        internal void SetDate(DateTime day, bool navigate = false)
        {
            if (day.Year < 1900 || day.Year > 9997) return;
            zoneDraft = null;
            if (navigate && ReturnToOverview != null) ReturnToOverview();
            SelectedDay = day;
            if (rangeSettings.WeekView && rangeSettings.DetailView == null && !navigate && cells.ContainsKey(day)) { RenderSelection(); return; }
            var changedMonth = FirstOfMonth(day) != month;
            var changedWeek = rangeSettings.WeekView && Monday(day) != Monday(anchor);
            anchor = day;
            if (changedMonth || changedWeek || rangeSettings.DetailView != null)
            {
                month = FirstOfMonth(day);
                Render();
                openMonth(month);
            }
            else
                RenderSelection();
        }

        internal static DateTime Monday(DateTime day) { return day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7)); }

        internal void ApplyRange(DesktopSize settings)
        {
            if (audienceButton != null) audienceButton.Content = CalendarVisibility.Label(settings.Audience) + " ▾";
            var before = rangeSettings;
            rangeSettings = settings;
            if (before.DetailView == settings.DetailView && before.WeekView == settings.WeekView && before.WeeksBefore == settings.WeeksBefore &&
                before.WeeksAfter == settings.WeeksAfter && before.KoreanHolidays == settings.KoreanHolidays &&
                before.VietnamHolidays == settings.VietnamHolidays && before.ShowLunar == settings.ShowLunar &&
                before.FolderByWeek == settings.FolderByWeek) return;
            if (before.WeekView != settings.WeekView || before.DetailView != settings.DetailView) { anchor = SelectedDay; month = FirstOfMonth(anchor); }
            Render();
            openMonth(month);
        }

        private void ChooseRange()
        {
            var menu = Ui.Menu();
            Action<int> apply = span =>
            {
                var size = preferences.Size.Copy();
                size.WeekView = span != 0;
                size.DetailView = null;
                if (span != 0) size.WeeksBefore = size.WeeksAfter = span;
                preferences.Apply(size);
                if (!preferences.Save()) ShowNotice("보기 설정을 저장하지 못했어요.");
            };
            menu.Items.Add(Ui.MenuAction("월간 달력", delegate { apply(0); }));
            menu.Items.Add(Ui.MenuAction("앞 2주 · 이번 주 · 뒤 2주", delegate { apply(2); }));
            menu.Items.Add(Ui.MenuAction("앞 3주 · 이번 주 · 뒤 3주", delegate { apply(3); }));
            foreach (var name in new[] { "주", "일", "목록" })
            {
                var selected = name;
                menu.Items.Add(Ui.MenuAction(name + " 보기", delegate { ChooseView(selected); }));
            }
            menu.Items.Add(Ui.MenuAction("앞뒤 주 수 직접 설정…", delegate { showAppearance(); }));
            menu.PlacementTarget = rangeButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void Render()
        {
            renderAfterEntry = false;
            bool refocus = dates.IsKeyboardFocusWithin && Keyboard.FocusedElement is DayCell;
            SetDropTarget(null);
            calendarGrid.Visibility = rangeSettings.DetailView == null ? Visibility.Visible : Visibility.Collapsed;
            alternate.Visibility = rangeSettings.DetailView == null ? Visibility.Collapsed : Visibility.Visible;
            if (rangeSettings.DetailView != null) { RenderAgenda(); return; }
            var preceding = ((int)month.DayOfWeek + 6) % 7;
            var rolling = rangeSettings.WeekView;
            var first = rolling ? Monday(anchor).AddDays(-7 * rangeSettings.WeeksBefore) : month.AddDays(-preceding);
            dates.Rows = rolling ? 1 + rangeSettings.WeeksBefore + rangeSettings.WeeksAfter :
                (preceding + DateTime.DaysInMonth(month.Year, month.Month) + 6) / 7;
            var last = first.AddDays(7 * dates.Rows - 1);
            LoadPeriod(first, last);
            var title = (rolling ? first : month).ToString("yyyy년 M월", CultureInfo.InvariantCulture);
            if (rolling && FirstOfMonth(first) != FirstOfMonth(last))
                title += " – " + last.ToString(first.Year == last.Year ? "M월" : "yyyy년 M월", CultureInfo.InvariantCulture);
            monthTitle.Text = title;
            UpdateTodayCaption(head.ActualWidth >= 840);
            rangeButton.Content = !rolling ? "월간 ▾" : rangeSettings.WeeksBefore == rangeSettings.WeeksAfter
                ? "앞뒤 " + rangeSettings.WeeksBefore + "주 ▾" : "앞 " + rangeSettings.WeeksBefore + " · 뒤 " + rangeSettings.WeeksAfter + "주 ▾";
            rangeFooter.Text = first.ToString("M.d") + " – " + last.ToString("M.d");
            AutomationProperties.SetName(previousPage, rolling ? "이전 주" : "이전 달");
            AutomationProperties.SetName(nextPage, rolling ? "다음 주" : "다음 달");
            previousPage.ToolTip = AutomationProperties.GetName(previousPage);
            nextPage.ToolTip = AutomationProperties.GetName(nextPage);
            weekNumbers.Rows = dates.Rows;
            weekNumbers.Children.Clear();
            for (var row = 0; row < dates.Rows; row++) weekNumbers.Children.Add(WeekLabel(first.AddDays(7 * row)));
            FitRows();
            if (quickEntry != null)
            {
                var previous = quickEntry.Parent as Panel;
                if (previous != null) previous.Children.Remove(quickEntry);
            }
            cells.Clear();
            previews.Clear();
            folders.Clear();
            dates.Children.Clear();
            for (var index = 0; index < dates.Rows * 7; index++)
            {
                var day = first.AddDays(index);
                var items = EntriesOn(day);
                var stored = rangeSettings.Audience == CalendarAudience.Life ? new string[0] : archive.NamesOn(day,false);
                folders.Add(day, stored);
                var cell = MakeCell(day, items, stored);
                cells.Add(day, cell);
                dates.Children.Add(cell);
            }
            RenderSelection();
            if (refocus) FocusSelectedDay(false);
        }

        internal static int IsoWeek(DateTime day, out int year)
        {
            var thursday = day.AddDays(3 - ((int)day.DayOfWeek + 6) % 7);
            year = thursday.Year;
            return CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(thursday, CalendarWeekRule.FirstFourDayWeek, DayOfWeek.Monday);
        }

        private Border WeekLabel(DateTime monday)
        {
            int year;
            var number = IsoWeek(monday, out year);
            var current = today >= monday && today < monday.AddDays(7);
            var text = Ui.Text(number + "W", 11, current ? Ui.Accent : Ui.Dim, true);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(text);
            var label = new Border
            {
                Background = current ? Ui.CalendarCurrentWeek : Ui.WeekGutter, BorderBrush = current ? Ui.Accent : Ui.CalendarGrid,
                BorderThickness = current ? new Thickness(2, 0, 0, 0) : new Thickness(0, 0, 1, 1), Child = stack
            };
            label.ToolTip = (current ? "이번 주 · " : "") + year + "년 " + number + "주차 · " + monday.ToString("M.d") + " – " + monday.AddDays(6).ToString("M.d");
            AutomationProperties.SetName(label, (string)label.ToolTip);
            if (rangeSettings.Audience == CalendarAudience.Life) return label;
            var stored = archive.NamesOn(monday,true);
            if (archive.ByWeek || stored.Length > 0)
            {
                // Weekly archive: the week's folder lives on the week number, not on every date.
                var open = Ui.Button("", delegate { OpenFolders(monday,true); });
                open.Padding = new Thickness(0, 2, 0, 2);
                open.Margin = new Thickness(0, 4, 0, 0);
                var badge = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                var clip = Ui.Icon("\uE8B7", 12, stored.Length > 0 ? Ui.FolderAccent : Ui.Faint);
                clip.HorizontalAlignment = HorizontalAlignment.Center;
                badge.Children.Add(clip);
                if (stored.Length > 0)
                {
                    var count = Ui.Text(stored.Length.ToString(CultureInfo.InvariantCulture), 11, Ui.FolderAccent, true);
                    count.HorizontalAlignment = HorizontalAlignment.Center;
                    badge.Children.Add(count);
                }
                open.Content = badge;
                open.ToolTip = number + "주차 이력 폴더 열기" + (stored.Length > 0 ? "\n" + String.Join("\n", stored.Take(8)) +
                    (stored.Length > 8 ? "\n외 " + (stored.Length - 8) + "개" : "") : "");
                AutomationProperties.SetName(open, number + "주차 이력 " + stored.Length + "개 열기");
                stack.Children.Add(open);
            }
            return label;
        }

        internal CalendarEntry[] EntriesOn(DateTime day)
        {
            // Entries spanning several days come first so their bars line up from one date to the next.
            return events.Where(item => item.OccursOn(day)).OrderBy(item => item.LastDay == item.Start.Date)
                .ThenBy(item => !item.AllDay).ThenBy(item => item.Start).ToArray();
        }

        private bool SameRow(CalendarEntry entry, DateTime other, int row)
        {
            return Array.IndexOf(EntriesOn(other), entry) == row;
        }

        private Border MakeCell(DateTime day, CalendarEntry[] items, string[] stored)
        {
            var cell = new DayCell
            {
                Background = CellBackground(day), AllowDrop = true, Focusable = true, Tag = day,
                BorderThickness = new Thickness(0, 0, 1, 1), BorderBrush = Ui.CalendarGrid,
                ClipToBounds = true
            };
            AutomationProperties.SetName(cell, PlannerStore.DayKey(day));
            KeyboardNavigation.SetTabNavigation(cell, KeyboardNavigationMode.None);
            cell.GotKeyboardFocus += DayFocusChanged;
            cell.LostKeyboardFocus += DayFocusChanged;
            cell.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ClickCount == 1 && !cells.ContainsKey(day)) return;
                if (e.ClickCount == 2)
                {
                    BeginQuickEntry(day);
                    e.Handled = true;
                }
                else if (cells.ContainsKey(day))
                {
                    SelectedDay = day;
                    FocusSelectedDay();
                    RenderSelection();
                    if (DaySelected != null) DaySelected(day);
                }
            };
            cell.KeyDown += DayKeyDown;
            cell.PreviewDragEnter += OnDragOver;
            cell.PreviewDragOver += OnDragOver;
            cell.PreviewDragLeave += delegate(object sender, DragEventArgs e)
            {
                var p = e.GetPosition(cell);
                if (dropTarget == cell && (p.X < 0 || p.Y < 0 || p.X >= cell.ActualWidth || p.Y >= cell.ActualHeight))
                    SetDropTarget(null);
            };
            cell.PreviewDrop += OnArchiveDrop;
            cell.ContextMenu = DateMenu(day, items);
            var content = new DockPanel { LastChildFill = true, Margin = new Thickness(5, 2, 5, 3) };
            var dayBar = new DockPanel { LastChildFill = true, Height = DayBarHeight };
            if (stored.Length > 0)
            {
                var folder = ArchiveButton(day, stored);
                DockPanel.SetDock(folder, Dock.Right);
                dayBar.Children.Add(folder);
            }
            if (items.Length > rowCapacity)
            {
                var more = Ui.Button("외 " + (items.Length - rowCapacity) + "건", delegate { ShowDay(day, items); }, null, Ui.Ink);
                more.Padding = new Thickness(4, 0, 4, 2);
                more.FontSize = 11;
                more.ToolTip = "이날 일정 " + items.Length + "개";
                DockPanel.SetDock(more, Dock.Right);
                dayBar.Children.Add(more);
            }
            if (rangeSettings.ShowLunar)
            {
                var lunar = LunarText(day);
                if (lunar != null)
                {
                    DockPanel.SetDock(lunar, Dock.Right);
                    dayBar.Children.Add(lunar);
                }
            }
            var korean = rangeSettings.KoreanHolidays ? CalendarHolidays.Name(day, false) : "";
            var vietnam = rangeSettings.VietnamHolidays ? CalendarHolidays.Name(day, true) : "";
            var ink = korean.Length > 0 ? Ui.Sunday : vietnam.Length > 0 ? Ui.NextWeekAccent :
                day.Month != month.Month && !rangeSettings.WeekView ? Ui.Faint : day.DayOfWeek == DayOfWeek.Sunday ? Ui.Sunday :
                day.DayOfWeek == DayOfWeek.Saturday ? Ui.CloudAccent : Ui.Ink;
            var monthStart = day.Day == 1;
            var number = Ui.Text((day == today ? "오늘 " : "") + (monthStart ? day.ToString("M월 d일", CultureInfo.InvariantCulture) : day.Day.ToString(CultureInfo.InvariantCulture)),
                eventTextSize + (monthStart ? 2 : 4), day == today ? Ui.AccentInk : monthStart ? Ui.Ink : ink,
                monthStart || day == today || day.Month == month.Month);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            var badge = new Border
            {
                Child = number, CornerRadius = new CornerRadius(7), Padding = new Thickness(5, 1, 5, 1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Background = day == today ? Ui.Accent : monthStart ? Ui.CalendarMonthLabel : null
            };
            if (day == today) AutomationProperties.SetHelpText(cell, "오늘");
            FrameworkElement dateLabel = badge;
            if (ConflictTimesOn != null && items.Any(e => !e.IsBusyPlaceholder && CalendarVisibility.CanConflict(e)))
            {
                var times = ConflictTimesOn(day);
                if (times.Length > 0)
                {
                    var hint = "일정 겹침 · " + String.Join(", ", times);
                    var marker = Ui.Text("겹침", 11, Ui.NextWeekAccent, true);
                    marker.Margin = new Thickness(3, 0, 3, 0);
                    marker.ToolTip = hint;
                    AutomationProperties.SetName(marker, hint);
                    AutomationProperties.SetHelpText(cell, day == today ? "오늘 · " + hint : hint);
                    var labels = new StackPanel { Orientation = Orientation.Horizontal };
                    labels.Children.Add(badge);
                    labels.Children.Add(marker);
                    dateLabel = labels;
                }
            }
            if (monthStart) dateLabel = new Viewbox { Child = dateLabel, StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(dateLabel, Dock.Left);
            dayBar.Children.Insert(0, dateLabel);
            var holidays = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var vn in new[]{false,true})
            {
                var label = vn ? vietnam : korean;
                if (label.Length == 0) continue;
                var caption = Ui.Text((vn ? "VN " : "KR ") + label, 11, vn ? Ui.NextWeekAccent : Ui.Sunday, true);
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                caption.ToolTip = caption.Text;
                holidays.Children.Add(caption);
            }
            dayBar.Children.Add(holidays);
            DockPanel.SetDock(dayBar, Dock.Top);
            content.Children.Add(dayBar);
            var preview = new StackPanel();
            previews.Add(day, preview);
            if (quickEntry != null && quickDay == day) preview.Children.Add(quickEntry);
            var visibleItems = Math.Min(items.Length, rowCapacity);
            var extraLines = rowCapacity - visibleItems;
            for (var index = 0; index < visibleItems; index++)
                preview.Children.Add(EventButton(day, items[index], EventHeight, index < extraLines, index));
            content.Children.Add(preview);
            var layer = new Grid();
            if (monthStart)
                layer.Children.Add(new Border { IsHitTestVisible = false, BorderBrush = Ui.CalendarMonthEdge,
                    BorderThickness = new Thickness(3, 0, 0, 0) });
            layer.Children.Add(content);
            AddReceipt(layer,day);
            cell.Child = layer;
            return cell;
        }

        private Button ArchiveButton(DateTime day, string[] stored)
        {
            var button = Ui.Button("", delegate { OpenFolders(day,false); });
            button.Padding = new Thickness(4, 1, 4, 1);
            button.Margin = new Thickness(2, 0, 0, 0);
            button.Height = 23;
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var clip = Ui.Icon("\uE723", 11, Ui.FolderAccent);
            clip.Margin = new Thickness(0, 0, 4, 0);
            content.Children.Add(clip);
            content.Children.Add(Ui.Text(stored.Length.ToString(CultureInfo.InvariantCulture), 11, Ui.FolderAccent));
            button.Content = content;
            button.ToolTip = String.Join("\n", stored.Take(8)) + (stored.Length > 8 ? "\n외 " + (stored.Length - 8) + "개" : "");
            AutomationProperties.SetName(button, PlannerStore.DayKey(day) + " 이력 " + stored.Length + "개 열기");
            return button;
        }

        private ContextMenu DateMenu(DateTime day, CalendarEntry[] items)
        {
            var menu = Ui.Menu();
            menu.Items.Add(Ui.MenuAction(FolderMenuLabel(), delegate { OpenFolders(day); }));
            menu.Items.Add(Ui.MenuAction("파일 보관…", delegate { ChooseFiles(day); }));
            menu.Items.Add(Ui.MenuAction("폴더 보관…", delegate { ChooseFolder(day); }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Ui.MenuAction("일정 추가", delegate { BeginQuickEntry(day, "", text => saveQuickEvent(day, "일정: " + text)); }));
            menu.Items.Add(Ui.MenuAction("메모 쓰기", delegate { BeginQuickEntry(day, "", text => saveQuickEvent(day, "메모: " + text)); }));
            if (items.Length == 1 && !items[0].IsBusyPlaceholder)
                menu.Items.Add(EditAction(items[0]));
            else if (items.Length > 1)
                menu.Items.Add(Ui.MenuAction("이 날짜 일정 보기", delegate { ShowDay(day, items); }));
            if (OpenMeetingOptions != null)
                menu.Items.Add(Ui.MenuAction("30분 회의 후보…", delegate { OpenMeetingOptions(day); }));
            menu.Items.Add(Ui.MenuAction("상세 일정 추가…", delegate { SetDate(day); openDetailedEditor(day); }));
            return menu;
        }

        private string FolderMenuLabel()
        {
            return archive.ByWeek ? "이 주 이력 폴더 열기" : "이 날짜 이력 폴더 열기";
        }

        // "(음)10.22", with the solar term in front on its day: "대설 (음)10.28".
        private FrameworkElement LunarText(DateTime day)
        {
            var lunar = LunarCalendar.Date(day);
            var term = LunarCalendar.SolarTerm(day);
            if (lunar.Length == 0 && term.Length == 0) return null;
            var text = Ui.Text("", Math.Max(11, eventTextSize - 1), Ui.Dim);
            if (term.Length > 0) text.Inlines.Add(new Run(term + (lunar.Length > 0 ? " " : "")) { Foreground = Ui.Accent, FontWeight = FontWeights.SemiBold });
            if (lunar.Length > 0) text.Inlines.Add(new Run("(음)" + lunar));
            text.Margin = new Thickness(4, 0, 2, 0);
            text.ToolTip = UnifiedSearch.Join(term.Length > 0 ? "절기 " + term : "", lunar.Length > 0 ? "음력 " + lunar.Replace(".", "월 ") + "일" : "");
            return text;
        }

        private MenuItem EditAction(CalendarEntry entry)
        { return Ui.MenuAction(EditLabel(entry), delegate { (EditEntry ?? openEvent)(entry); }); }

        private static string EditLabel(CalendarEntry entry)
        {
            if (entry.ReviewMeetingId != null) return "회의·회신 열기";
            return entry.IsTask ? "할 일 수정" : entry.IsLocal ? "일정 수정" : "읽기 전용 일정 보기";
        }

        // slot is the entry's position in a calendar cell; -1 for the day list, which shows every entry in full.
        private Button EventButton(DateTime day, CalendarEntry entry, double height, bool wrap = true, int slot = -1)
        {
            if(entry.IsBusyPlaceholder)
            {
                var busy=Ui.Text(entry.TimeOn(day)+"  바쁨",Math.Max(11,height-8),Ui.Dim);
                busy.TextTrimming=TextTrimming.CharacterEllipsis;
                busy.ToolTip="개인 일정 · 바쁨";
                var tile=Ui.Button("",null,null,Ui.Dim);
                tile.Content=busy;
                tile.Focusable=false;
                tile.IsHitTestVisible=false;
                return tile;
            }
            var memo = entry.IsLocal && entry.Category == WorkCategory.Note && renameMemo != null;
            var button = Ui.Button("", delegate { if (!memo) openEvent(entry); }, Ui.CalendarEvent, Ui.Ink);
            if (memo) button.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e)
            {
                e.Handled = true;
                BeginQuickEntry(day, entry.Title, text => renameMemo(entry.Id, text));
            };
            button.MinHeight = height;
            button.MaxHeight = wrap ? height * 2 : height;
            button.Margin = new Thickness(0, 0, 0, 2);
            // A multi-day entry runs into the cell edges, so the dates read as one bar; the title shows on its first day and each Monday.
            var last = entry.LastDay;
            // Join to the neighbouring date only when the entry sits on the same row there, so a bar never reads as another entry's.
            var continued = slot >= 0 && last > entry.Start.Date && day > entry.Start.Date && day.DayOfWeek != DayOfWeek.Monday &&
                SameRow(entry, day.AddDays(-1), slot);
            var goesOn = slot >= 0 && last > entry.Start.Date && day < last && day.DayOfWeek != DayOfWeek.Sunday &&
                SameRow(entry, day.AddDays(1), slot);
            var quiet = continued;
            if (continued || goesOn) { button.Margin = new Thickness(continued ? -6 : 0, 0, goesOn ? -7 : 0, 2); wrap = false; button.MaxHeight = height; }
            button.Padding = new Thickness(4, 0, 5, 1);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var row = new DockPanel { LastChildFill = true };
            var time = entry.TimeOn(day);
            var category = entry.IsLocal && entry.Category != WorkCategory.Schedule ? entry.CategoryLabel : "";
            var activity = WorkClassification.ActivityLabel(entry.Activity);
            var chosen = entry.IsLocal ? Ui.EntryColor(entry.Color) : null;
            var accent = chosen ?? Ui.ActivityAccent(entry.Activity, entry.IsLocal ? Ui.CategoryAccent(entry.Category) : Ui.CloudAccent);
            var shade = (Color)((SolidColorBrush)accent).Color;
            var emphasized = chosen != null || entry.LastDay > entry.Start.Date || entry.IsTask || entry.ReviewMeetingId != null;
            button.Background = emphasized ? new SolidColorBrush(Color.FromArgb((byte)(chosen != null ? 86 : 52), shade.R, shade.G, shade.B)) : Brushes.Transparent;
            var stripe = new Border
            {
                Width = 3, VerticalAlignment = VerticalAlignment.Stretch, Background = accent, CornerRadius = new CornerRadius(1),
                Margin = new Thickness(0, 3, 5, 3)
            };
            DockPanel.SetDock(stripe, Dock.Left);
            if (!continued && emphasized) row.Children.Add(stripe);
            var title = Ui.Text("", eventTextSize + 1, entry.Completed ? Ui.Dim : Ui.Ink, entry.IsTask && !entry.Completed);
            if (!entry.AllDay && !continued) title.Inlines.Add(new Run(time + "  ") { Foreground = accent, FontWeight = FontWeights.SemiBold });
            if (!quiet) title.Inlines.Add(new Run((entry.IsTask && !entry.ShowAsFree ? "마감 · " : "")+entry.Title));
            title.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
            if (entry.Completed) title.TextDecorations = TextDecorations.Strikethrough;
            if (wrap)
            {
                title.LineHeight = eventTextSize + 5;
                title.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                title.MaxHeight = title.LineHeight * 2;
                title.ClipToBounds = true;
            }
            else title.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(title);
            button.Content = row;
            button.ToolTip = UnifiedSearch.Join(time, AppointmentTime.Dual(entry), activity, category, entry.Title, entry.Location, entry.ReviewMeetingId == null ? null : entry.Description, entry.Completed ? "완료" : "");
            AutomationProperties.SetName(button, (string)button.ToolTip);
            var menu = Ui.Menu();
            menu.Items.Add(EditAction(entry));
            if (!entry.IsTask && entry.ReviewMeetingId == null && OpenWorkspace != null && CalendarVisibility.Details(CalendarAudience.Work, entry))
                menu.Items.Add(Ui.MenuAction("회의 자료·회신 열기", delegate { OpenWorkspace("회의·회신", entry.Start.Date, entry.Id); }));
            if (entry.SubscriptionKey != null && SetEventExclusion != null)
            {
                var exclude = Ui.MenuAction("이 일정은 AI 첨부에서 제외", delegate { SetEventExclusion(entry, !entry.ExcludeFromAI); });
                exclude.IsCheckable = true;
                exclude.IsChecked = entry.ExcludeFromAI;
                menu.Items.Add(exclude);
            }
            if (entry.IsLocal && !entry.IsTask && MoveEntry != null) EnableEntryDrag(button, entry);
            menu.Items.Add(Ui.MenuAction(FolderMenuLabel(), delegate { OpenFolders(day); }));
            if (entry.IsLocal && setColor != null) menu.Items.Add(ColorRow(entry, menu));
            button.ContextMenu = menu;
            return button;
        }

        // A row of colour swatches in the entry's right-click menu; the first one goes back to the automatic colour.
        private MenuItem ColorRow(CalendarEntry entry, ContextMenu menu)
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.Text("색상", 11, Ui.Dim));
            var swatches = new WrapPanel { Margin = new Thickness(-3, 4, 0, 0), MaxWidth = 200 };
            for (var i = -1; i < Ui.EntryColorKeys.Length; i++)
            {
                var key = i < 0 ? null : Ui.EntryColorKeys[i];
                var name = i < 0 ? "기본 색" : Ui.EntryColorNames[i];
                var current = i < 0 ? Ui.EntryColor(entry.Color) == null : entry.Color == key;
                var dot = new System.Windows.Shapes.Ellipse { Width = 16, Height = 16, Fill = i < 0 ? Brushes.Transparent : Ui.EntryColor(key),
                    Stroke = current ? Ui.Ink : i < 0 ? Ui.Dim : null, StrokeThickness = current ? 2 : 1 };
                var swatch = Ui.Button("", null);
                swatch.Content = dot;
                swatch.Width = 24;
                swatch.Height = 24;
                swatch.Padding = new Thickness(0);
                swatch.ToolTip = name;
                AutomationProperties.SetName(swatch, "색상 " + name);
                swatch.Click += delegate
                {
                    menu.IsOpen = false;
                    try { setColor(entry.Id, key); } catch (PlannerInputException) { }
                };
                swatches.Children.Add(swatch);
            }
            panel.Children.Add(swatches);
            var item = Ui.MenuAction("", null);
            item.Header = panel;
            item.StaysOpenOnClick = true;
            return item;
        }

        private Brush CellBackground(DateTime day)
        {
            if (Monday(day) == Monday(today)) return Ui.CalendarCurrentWeek;
            if (FirstOfMonth(day) == month) return Ui.CalendarCell;
            return rangeSettings.WeekView ? Ui.CalendarAdjacentMonth : Ui.CalendarOffMonth;
        }

        private void SetDropTarget(Border target)
        {
            if (dropTarget == target) return;
            var previous = dropTarget;
            dragHold.Stop();
            if (previous != null && dropHint != null) ((Grid)previous.Child).Children.Remove(dropHint);
            dropHint = null;
            dropReady = false;
            dropConflict = false;
            dropCaption = null;
            dropTarget = target;
            if (previous != null) PaintCell(previous);
            if (dropTarget != null)
            {
                dropCaption = DropCaption((DateTime)target.Tag, out dropConflict);
                var ink = dropConflict ? Ui.Warning : Ui.Accent;
                var label = Ui.Text(dropCaption, 12, ink, true);
                label.TextWrapping = TextWrapping.Wrap;
                dropHint = new Border { Child=label, IsHitTestVisible=false, VerticalAlignment=VerticalAlignment.Bottom,
                    Background=Ui.Surface, BorderBrush=ink, BorderThickness=new Thickness(1), Padding=new Thickness(4) };
                ((Grid)target.Child).Children.Add(dropHint);
                PaintCell(dropTarget);
                if (moving == null && movingTask == null) dragHold.Start();
            }
            else dragData = null;
            UpdateFooter();
        }

        private void PaintCell(Border cell)
        {
            var day = (DateTime)cell.Tag;
            var dragging = cell == dropTarget;
            bool current = day == SelectedDay;
            bool focused = cell.IsKeyboardFocused;
            var selected = current && day != today;
            KeyboardNavigation.SetIsTabStop(cell, current);
            AutomationProperties.SetItemStatus(cell, dragging ? dropCaption.Replace("\n", " · ") : current ? (day == today ? "오늘 · 선택됨" : "선택됨") : day == today ? "오늘" : "");
            cell.Background = dragging ? (dropReady ? Ui.DropHighlight : Ui.CalendarSelected) : CellBackground(day);
            cell.BorderBrush = dragging && dropConflict ? Ui.Warning : dragging || focused ? Ui.Accent : selected ? Ui.CloudAccent : Ui.CalendarGrid;
            cell.BorderThickness = focused ? new Thickness(2) : dragging || selected ? new Thickness(1) : new Thickness(0, 0, 1, 1);
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            if (IsMove(e.Data))
            {
                e.Handled = true;
                e.Effects = e.AllowedEffects & DragDropEffects.Move;
                if (moving != null && !CalendarVisibility.Details(rangeSettings.Audience, moving)) e.Effects = DragDropEffects.None;
                SetDropTarget(e.Effects == DragDropEffects.Move ? (Border)sender : null);
                return;
            }
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, false))
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                SetDropTarget(null);
                return;
            }
            if (!ReferenceEquals(dragData, e.Data))
            {
                dragData = e.Data;
                dragHasItems = DropPaths(e.Data).Length > 0;
            }
            e.Effects = dragHasItems ? FileEffect(e.AllowedEffects) : DragDropEffects.None;
            e.Handled = true;
            SetDropTarget(e.Effects != DragDropEffects.None ? (Border)sender : null);
        }

        private DragDropEffects FileEffect(DragDropEffects allowed)
        {
            if (archive.LinkImports && (allowed & DragDropEffects.Link) != 0) return DragDropEffects.Link;
            return allowed & DragDropEffects.Copy;
        }

        private string DropCaption(DateTime date, out bool conflict)
        {
            conflict = false;
            if (movingTask != null) return date.ToString("M월 d일") + " · 작업일 지정";
            if (moving == null) return FolderArchive.DestinationLabel(date, archive.ByWeek, archive.LinkImports);
            var target = date.ToString("M월 d일 (ddd)", CultureInfo.GetCultureInfo("ko-KR"));
            if (date == moving.Start.Date) return target + " · 현재 날짜";
            var proposal = AppointmentTime.MoveTo(moving, date, ReadDisplayZone());
            if (proposal == null) return target + " · 같은 시각으로 이동 불가";
            var time = proposal.AllDay ? "종일" : CalendarVisibility.ClockRange(proposal.Start, proposal.End, date);
            if (proposal.AllDay && proposal.LastDay > date) time += " · " + proposal.LastDay.ToString("M/d", CultureInfo.InvariantCulture) + "까지";
            var caption = target + " · " + time;
            if (moving.Id != RecurringPlan.SeriesId(moving.Id)) caption += " · 이번 회차";
            if (!CalendarVisibility.ReservesTime(proposal)) return caption;
            var occupied = ReadAppointments == null ? events : ReadAppointments(date, proposal.LastDay);
            var overlaps = CalendarVisibility.MoveConflicts(moving, proposal, occupied);
            conflict = overlaps.Length > 0;
            if (!conflict) return caption + "\n겹치는 일정 없음";
            return caption + "\n겹침 " + String.Join(", ", overlaps.Take(2)) +
                (overlaps.Length > 2 ? " 외 " + (overlaps.Length - 2) + "구간" : "");
        }

        private bool IsMove(IDataObject data)
        {
            var id = movingTask ?? (moving == null ? null : moving.Id);
            return id != null && data.GetDataPresent(MoveFormat, false) && Equals(data.GetData(MoveFormat, false), id);
        }

        private void OnArchiveDrop(object sender, DragEventArgs e)
        {
            SetDropTarget(null);
            dragData = null;
            if (IsMove(e.Data))
            {
                e.Handled = true;
                e.Effects = DragDropEffects.None;
                if ((e.AllowedEffects & DragDropEffects.Move) == 0) return;
                var target = (DateTime)((Border)sender).Tag;
                if (movingTask != null && AssignTask != null)
                {
                    AssignTask(movingTask, target);
                    e.Effects = DragDropEffects.Move;
                }
                else if (moving != null && MoveEntry != null && MoveEntry(moving, target)) e.Effects = DragDropEffects.Move;
                return;
            }
            if (!e.Data.GetDataPresent(DataFormats.FileDrop, false))
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                SetDropTarget(null);
                return;
            }
            var paths = DropPaths(e.Data);
            e.Effects = paths.Length > 0 ? FileEffect(e.AllowedEffects) : DragDropEffects.None;
            e.Handled = true;
            if (e.Effects != DragDropEffects.None) ImportItems((DateTime)((Border)sender).Tag, paths);
        }

        private static string[] DropPaths(IDataObject data)
        {
            try { return data.GetData(DataFormats.FileDrop, false) as string[] ?? new string[0]; }
            catch (COMException) { return new string[0]; }
        }

        private void ChooseFolder(DateTime day)
        {
            SetDate(day);
            try
            {
                var window = Window.GetWindow(this);
                var handle = window == null ? IntPtr.Zero : new WindowInteropHelper(window).Handle;
                var source = FolderPicker.Choose(handle, null, "이 날짜에 보관할 폴더 선택");
                if (source != null) ImportItems(day, new[] { source });
            }
            catch (COMException)
            {
                ShowFolderFeedback(day, "폴더 선택 창을 열 수 없어요.");
            }
        }

        internal void PickArchiveItems(DateTime day)
        {
            var menu = Ui.Menu();
            menu.Items.Add(Ui.MenuAction("파일 보관…", delegate { ChooseFiles(day); }));
            menu.Items.Add(Ui.MenuAction("폴더 보관…", delegate { ChooseFolder(day); }));
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        private void ChooseFiles(DateTime day)
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Multiselect=true, CheckFileExists=true, Title="보관할 파일 선택" };
            if (picker.ShowDialog() == true) ImportItems(day,picker.FileNames);
        }

        internal void OpenFolders(DateTime day) { OpenFolders(day,archive.ByWeek); }

        private void OpenFolders(DateTime day, bool byWeek)
        {
            SetDate(day);
            try { archive.OpenDay(day,byWeek); }
            catch (IOException) { ShowFolderFeedback(day, "이력 폴더를 열 수 없어요."); }
            catch (UnauthorizedAccessException) { ShowFolderFeedback(day, "이력 폴더를 열 권한이 없어요."); }
            catch (Win32Exception) { ShowFolderFeedback(day, "파일 탐색기를 열 수 없어요."); }
        }

        private async void ImportItems(DateTime day, string[] paths)
        {
            var byWeek = archive.ByWeek;
            var link = archive.LinkImports;
            importsInProgress++;
            RenderSelection();
            FolderImportResult imported = null;
            Exception failure = null;
            try { imported = await archive.ImportAsync(day, paths, byWeek, link).ConfigureAwait(false); }
            catch (Exception error)
            {
                // ImportAsync already reports ordinary file errors per item; anything else must not end the app.
                CrashLog.Write("import", error);
                failure = error;
            }
            if (Dispatcher.HasShutdownStarted) return;
            await Dispatcher.InvokeAsync(delegate
            {
                importsInProgress--;
                if (failure != null)
                {
                    ShowFolderFeedback(day, "자료를 보관하지 못했어요.", failure.Message);
                    return;
                }
                var names = imported.Paths.Select(Path.GetFileName).ToArray();
                var summary = imported.Added + "건 보관" + (imported.Errors.Count > 0 ? " · 실패 " + imported.Errors.Count + "건" : "");
                var detail = String.Join("\n",new[] { byWeek ? archive.WeekPath(day) : archive.DayPath(day) }.Concat(names).Concat(imported.Errors));
                var caption = names.Length > 0 ? names[0] + (names.Length > 1 ? " 외 " + (names.Length-1) + "건" : "") : imported.Errors.FirstOrDefault();
                RecordReceipt(day,byWeek,summary,caption,detail);
                ShowFolderFeedback(day, summary, detail);
            });
        }

        private sealed class ArchiveReceipt
        {
            internal bool ByWeek;
            internal string Summary, Name, Detail;
        }
        private readonly Dictionary<DateTime,ArchiveReceipt> receipts = new Dictionary<DateTime,ArchiveReceipt>();

        private void RecordReceipt(DateTime day, bool byWeek, string summary, string name, string detail)
        {
            var value = new ArchiveReceipt {ByWeek=byWeek,Summary=summary,Name=name,Detail=detail};
            receipts[day]=value;
            Border cell;
            if (cells.TryGetValue(day,out cell)) AddReceipt((Grid)cell.Child,day);
            var timer = new DispatcherTimer {Interval=TimeSpan.FromSeconds(12)};
            timer.Tick += delegate
            {
                timer.Stop();
                ArchiveReceipt current;
                if (!receipts.TryGetValue(day,out current) || current!=value) return;
                receipts.Remove(day);
                if (cells.TryGetValue(day,out cell)) AddReceipt((Grid)cell.Child,day);
            };
            timer.Start();
        }

        private void AddReceipt(Grid layer, DateTime day)
        {
            var prior=layer.Children.OfType<Button>().FirstOrDefault(item=>item.Tag is ArchiveReceipt);
            if(prior!=null) layer.Children.Remove(prior);
            ArchiveReceipt receipt;
            if(!receipts.TryGetValue(day,out receipt)) return;
            var text=Ui.Text(receipt.Summary+" · 폴더 열기\n"+receipt.Name,11,Ui.Ink);
            text.TextTrimming=TextTrimming.CharacterEllipsis;
            var open=Ui.Button("",delegate { OpenFolders(day,receipt.ByWeek); },Ui.Surface,Ui.Accent);
            open.Tag=receipt;
            open.Content=text;
            open.VerticalAlignment=VerticalAlignment.Bottom;
            open.Padding=new Thickness(4,2,4,2);
            open.HorizontalContentAlignment=HorizontalAlignment.Left;
            open.ToolTip=receipt.Detail;
            AutomationProperties.SetName(open,day.ToString("M월 d일")+" "+receipt.Summary+" "+receipt.Name+" · 폴더 열기");
            layer.Children.Add(open);
        }

        private void ShowFolderFeedback(DateTime day, string message, string detail = null)
        {
            feedbackDay = day;
            folderFeedback = message;
            folderFeedbackDetail = detail;
            RenderSelection();
        }

        private void ShowDay(DateTime day, CalendarEntry[] items)
        {
            if (DaySelected != null) { SetDate(day); DaySelected(day); return; }
            var bounds = DesktopLayout.Search(SystemParameters.WorkArea, preferences.Size, 380);
            var list = new StackPanel { Margin = new Thickness(12) };
            foreach (var entry in items)
                list.Children.Add(EventButton(day, entry, Math.Max(29, EventHeight)));
            var window = new Window
            {
                Title = PlannerStore.DayKey(day) + " 일정", Width = bounds.Width, Height = bounds.Height,
                Left = bounds.Left, Top = bounds.Top, WindowStartupLocation = WindowStartupLocation.Manual,
                WindowStyle = WindowStyle.ToolWindow, Background = Ui.Surface, Content = new ScrollViewer { Content = list }
            };
            window.Show();
        }

        private void RenderSelection()
        {
            foreach (var cell in cells.Values) PaintCell(cell);
            UpdateFooter();
        }

        private void UpdateFooter()
        {
            if (dropTarget != null)
            {
                selection.Foreground = dropConflict ? Ui.Warning : Ui.Accent;
                var day=(DateTime)dropTarget.Tag;
                selection.Text = dropCaption.Replace("\n", "  ·  ") + (dropReady && moving == null && movingTask == null ? "  "+archive.FolderPath(day) : "");
                selection.ToolTip = null;
                return;
            }
            var entries = EntriesOn(SelectedDay);
            var count = entries.Count(item => !item.IsTask);
            var tasks = entries.Length - count;
            string[] stored;
            folders.TryGetValue(SelectedDay, out stored);
            var inputError = quickEntry != null && quickDay == SelectedDay ? quickEntry.ErrorMessage : null;
            if (inputError == null && zoneDraft != null)
            {
                selection.Text = zoneDraft;
                selection.ToolTip = zoneDraft;
                selection.Foreground = Ui.Accent;
                return;
            }
            var status = inputError ?? (importsInProgress > 0 ? "자료 보관 중…" : feedbackDay == SelectedDay ? folderFeedback : notice);
            selection.Foreground = inputError == null ? Ui.Dim : Ui.Warning;
            var keyboard = Keyboard.FocusedElement is DayCell && dates.IsKeyboardFocusWithin;
            var first = keyboard ? entries.FirstOrDefault(e => !e.IsTask) : null;
            var summary = first == null ? "" : (first.AllDay || first.Start.Date != SelectedDay ? "" : first.Start.ToString("HH:mm") + " ") + first.Title;
            selection.Text = UnifiedSearch.Join(SelectedDay.ToString("M월 d일", CultureInfo.InvariantCulture),
                count > 0 ? "일정 " + count : "", tasks > 0 ? "할 일 " + tasks : "",
                stored != null && stored.Length > 0 ? "이력 " + stored.Length : "", status, summary, keyboard ? "F2 일정 입력" : "");
            selection.ToolTip = feedbackDay == SelectedDay ? folderFeedbackDetail : null;
        }

        private string FolderCaption(DateTime day)
        {
            if (!archive.ByWeek) return day.ToString("M월 d일", CultureInfo.InvariantCulture);
            int year;
            return IsoWeek(day, out year) + "주차";
        }

        private static DateTime FirstOfMonth(DateTime day) { return new DateTime(day.Year, day.Month, 1); }
    }
}
