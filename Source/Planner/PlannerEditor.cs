using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace CtrlDesk
{
    internal sealed class PlannerEditor
    {
        private readonly PlannerStore planner;
        private readonly DesktopPreferences preferences;

        internal PlannerEditor(PlannerStore planner, DesktopPreferences preferences)
        {
            this.planner = planner;
            this.preferences = preferences;
        }

        internal bool Appointment(DateTime day, string id = null, DateTime? moveTo = null)
        {
            var previous = id == null ? null : planner.Appointment(id);
            var occurrence = previous == null ? day.Date : AppointmentTime.OccurrenceDay(id, PlannerStore.ParseDay(previous.Day));
            if (id != null && (previous == null || (id != previous.Id && (id != RecurringPlan.OccurrenceId(previous.Id, occurrence) || !PlannerStore.ActiveOccurrence(previous, occurrence)))))
                return false;
            Action checkCurrent = delegate
            {
                if (previous != null && planner.Appointment(previous.Id) != previous)
                    throw new PlannerInputException("일정이 변경됐어요. 창을 닫고 다시 열어 주세요.");
            };
            var form = new EditForm(preferences, previous == null ? "일정 추가" : "일정 수정", 540);
            var title = form.Text("제목", previous == null ? "" : previous.Title);
            var when = form.Date("날짜", moveTo ?? occurrence);
            var weekOnly = form.WeekChoice(when, previous != null && previous.WeekOnly);
            var untilDay = EditForm.Picker(previous != null && !String.IsNullOrEmpty(previous.EndDay)
                ? (DateTime?)(moveTo ?? occurrence).AddDays((PlannerStore.ParseDay(previous.EndDay) - PlannerStore.ParseDay(previous.Day)).Days) : null);
            AutomationProperties.SetName(untilDay, "종료일  여러 날에 걸칠 때");
            var times = new UniformPair();
            var start = EditForm.Input("시작 시각", previous == null ? "" : previous.StartsAt);
            var end = EditForm.Input("종료 시각", previous == null ? "" : previous.EndsAt);
            times.Add("시작  예 09:30", start);
            times.Add("종료  선택", end);
            form.Add("시간을 비워두면 종일 일정", times);
            var zone = EditForm.Combo();
            foreach (var label in AppointmentTime.Labels) zone.Items.Add(label);
            zone.SelectedIndex = previous == null ? 0 : Math.Max(0, Array.IndexOf(AppointmentTime.Ids, previous.TimeZoneId));
            AutomationProperties.SetName(zone, "입력 시간대");
            zone.Width = 137;
            var zonedRow = new DockPanel { Margin = new Thickness(0, 4, 0, 3) };
            DockPanel.SetDock(zone, Dock.Left);
            zonedRow.Children.Add(zone);
            var zoneHint = Ui.Text("", 12, Ui.Accent);
            zoneHint.Margin = new Thickness(9, 0, 0, 0);
            zoneHint.VerticalAlignment = VerticalAlignment.Center;
            zoneHint.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetName(zoneHint, "서울·박닌 시각");
            zonedRow.Children.Add(zoneHint);
            form.AddRow(zonedRow);
            Action previewZone = delegate
            {
                zonedRow.Visibility = String.IsNullOrWhiteSpace(start.Text) || weekOnly.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
                zoneHint.Text = "";
                if (!when.SelectedDate.HasValue || zone.SelectedIndex <= 0 || zonedRow.Visibility != Visibility.Visible) return;
                try
                {
                    var preview = new PlannerAppointment { Day=PlannerStore.DayKey(when.SelectedDate.Value),
                        EndDay=untilDay.SelectedDate.HasValue ? PlannerStore.DayKey(untilDay.SelectedDate.Value) : null,
                        StartsAt=start.Text, EndsAt=end.Text }.ToEntry();
                    zoneHint.Text = AppointmentTime.Dual(preview.Start, preview.End, AppointmentTime.Ids[zone.SelectedIndex]);
                }
                catch (PlannerInputException) { }
            };
            zone.SelectionChanged += delegate { previewZone(); };
            start.TextChanged += delegate { previewZone(); };
            end.TextChanged += delegate { previewZone(); };
            when.SelectedDateChanged += delegate { previewZone(); };
            untilDay.SelectedDateChanged += delegate { previewZone(); };
            previewZone();
            form.Add("종료일  여러 날에 걸칠 때", untilDay);
            form.AddClassifications(previous == null ? WorkCategory.Automatic : previous.Category,
                previous != null ? previous.Activity : preferences.Size.Audience == CalendarAudience.Life ? DesignActivity.Family : DesignActivity.Automatic,
                WorkCategory.Automatic, WorkCategory.Schedule, WorkCategory.Meeting, WorkCategory.Note);
            var repeats = new UniformPair();
            var repeat = EditForm.Combo();
            foreach (var label in RecurringPlan.Labels) repeat.Items.Add(label);
            repeat.SelectedIndex = Math.Max(0, Array.IndexOf(RecurringPlan.Kinds, RecurringPlan.Normalize(previous == null ? null : previous.Repeat)));
            AutomationProperties.SetName(repeat, "반복");
            var until = EditForm.Picker(previous == null || String.IsNullOrEmpty(previous.RepeatUntil)
                ? (DateTime?)null : PlannerStore.ParseDay(previous.RepeatUntil));
            AutomationProperties.SetName(until, "반복 종료");
            until.IsEnabled = repeat.SelectedIndex > 0;
            repeat.SelectionChanged += delegate { until.IsEnabled = repeat.SelectedIndex > 0; };
            repeats.Add("반복", repeat);
            repeats.Add("반복 종료  선택", until);
            form.Add("반복  선택", repeats);
            if (previous != null && RecurringPlan.IsRepeating(previous.Repeat))
                form.AddScope(planner, previous, occurrence, repeats);
            var free = new CheckBox { Content = "참고 일정 · 시간을 점유하지 않음", IsChecked = previous != null && previous.ShowAsFree, Foreground = Ui.Dim };
            form.Add("시간 배치", free);
            var place = form.Text("장소  선택", previous == null ? "" : previous.Place);
            var notes = form.Text("메모  선택", previous == null ? "" : previous.Notes, true);
            form.Run(title, delegate
            {
                checkCurrent();
                if (!when.SelectedDate.HasValue) throw new PlannerInputException("날짜를 선택하세요.");
                var kind = RecurringPlan.Kinds[Math.Max(0, repeat.SelectedIndex)];
                var updated = new PlannerAppointment
                {
                    Id = previous == null ? null : previous.Id, Title = title.Text, WeekOnly = weekOnly.IsChecked == true,
                    Day = PlannerStore.DayKey(weekOnly.IsChecked == true ? CalendarView.Monday(when.SelectedDate.Value) : when.SelectedDate.Value),
                    TimeZoneId = AppointmentTime.Ids[Math.Max(0, zone.SelectedIndex)],
                    StartsAt = start.Text.Trim(), EndsAt = end.Text.Trim(), Place = place.Text.Trim(), Notes = notes.Text.Trim(),
                    EndDay = untilDay.SelectedDate.HasValue ? PlannerStore.DayKey(untilDay.SelectedDate.Value) : null,
                    SourcePrivate = previous != null && previous.SourcePrivate, ShowAsFree = free.IsChecked == true,
                    Category = form.Category, Activity = form.Activity, Repeat = kind,
                    RepeatUntil = kind.Length > 0 && until.SelectedDate.HasValue ? PlannerStore.DayKey(until.SelectedDate.Value) : null
                };
                if (previous == null) planner.Save(updated);
                else planner.EditOccurrence(id, occurrence, updated, form.Scope);
            }, previous == null ? (Action)null : delegate { checkCurrent(); planner.EditOccurrence(id, occurrence, null, form.Scope); },
                delegate { checkCurrent(); return form.DeletionQuestion(); });
            return true;
        }

        internal void Task(string id = null)
        {
            var previous = id == null ? null : planner.Task(id);
            Action checkCurrent = delegate
            {
                if (previous != null && planner.Task(previous.Id) != previous)
                    throw new PlannerInputException("할 일이 변경됐어요. 창을 닫고 다시 열어 주세요.");
            };
            var form = new EditForm(preferences, previous == null ? "할 일 추가" : "할 일 수정", 438);
            var title = form.Text("제목", previous == null ? "" : previous.Title);
            form.AddClassifications(previous == null ? WorkCategory.Automatic : previous.Category,
                previous != null ? previous.Activity : preferences.Size.Audience == CalendarAudience.Life ? DesignActivity.Family : DesignActivity.Automatic,
                WorkCategory.Automatic, WorkCategory.Task, WorkCategory.NextWeekTask);
            var due = form.Date("마감일  선택", previous == null || String.IsNullOrEmpty(previous.DueDay)
                ? (DateTime?)null : PlannerStore.ParseDay(previous.DueDay));
            var planned = form.Date("작업할 날짜  선택", previous == null || String.IsNullOrEmpty(previous.PlannedDay)
                ? (DateTime?)null : PlannerStore.ParseDay(previous.PlannedDay));
            var time = form.Text("마감 시각  선택", previous == null ? "" : previous.DueTime);
            var weekOnly = form.WeekChoice(due, previous != null && previous.WeekOnly);
            var notes = form.Text("메모  선택", previous == null ? "" : previous.Notes, true);
            form.Run(title, delegate
            {
                checkCurrent();
                planner.Save(new PlannerTask
                {
                    Id = previous == null ? null : previous.Id, Title = title.Text,
                    WeekOnly = due.SelectedDate.HasValue && weekOnly.IsChecked == true,
                    DueDay = due.SelectedDate.HasValue ? PlannerStore.DayKey(weekOnly.IsChecked == true ?
                        CalendarView.Monday(due.SelectedDate.Value) : due.SelectedDate.Value) : "",
                    DueTime = time.Text.Trim(), Notes = notes.Text.Trim(), Done = previous != null && previous.Done,
                    PlannedDay = planned.SelectedDate.HasValue ? PlannerStore.DayKey(planned.SelectedDate.Value) : null,
                    Category = form.Category, Activity = form.Activity
                });
            }, previous == null ? (Action)null : delegate { checkCurrent(); planner.DeleteTask(previous.Id); });
        }

        private sealed class EditForm
        {
            private readonly Window window;
            private readonly DockPanel layout;
            private readonly StackPanel fields;
            private readonly TextBlock error;
            private readonly StackPanel actions;
            private readonly StackPanel footer = new StackPanel();
            private readonly ComboBox categories = Combo("Tag");
            private readonly ComboBox activities = Combo("Tag");
            internal static ComboBox Combo(string valuePath = null)
            {
                var box = new ComboBox { FontSize = 13, Height = 31, Template = DesignUi.ComboSkin, ItemContainerStyle = DesignUi.ComboItem };
                if (valuePath != null) box.SelectedValuePath = valuePath;
                return box;
            }

            internal static DatePicker Picker(DateTime? date)
            {
                return FormControls.Date(date);
            }
            internal WorkCategory Category { get { return (WorkCategory)categories.SelectedValue; } }
            internal DesignActivity Activity { get { return (DesignActivity)activities.SelectedValue; } }

            internal EditForm(DesktopPreferences preferences, string title, double height)
            {
                var bounds = DesktopLayout.Search(SystemParameters.WorkArea, preferences.Size, height);
                window = new Window
                {
                    Title = title, Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height,
                    WindowStartupLocation = WindowStartupLocation.Manual, WindowStyle = WindowStyle.SingleBorderWindow,
                    ResizeMode = ResizeMode.CanResize, Background = Ui.Surface,
                    MinWidth = Math.Min(bounds.Width, 345), MinHeight = Math.Min(bounds.Height, 310),
                    FontFamily = Ui.Typeface
                };
                layout = new DockPanel { LastChildFill = true, Margin = new Thickness(17, 12, 17, 12) };
                FormControls.StyleScrolling(window);
                actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0) };
                error = Ui.Text("", 11, Ui.Accent);
                error.TextWrapping = TextWrapping.Wrap;
                footer.Children.Add(error);
                footer.Children.Add(actions);
                DockPanel.SetDock(footer, Dock.Bottom);
                layout.Children.Add(footer);
                fields = new StackPanel();
                layout.Children.Add(new ScrollViewer
                {
                    Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                });
                window.Content = layout;
            }

            private ComboBox scopePicker;
            private Func<RepeatScopePreview> preview;
            internal RepeatScope Scope { get { return scopePicker == null ? RepeatScope.One : (RepeatScope)scopePicker.SelectedIndex; } }
            internal string DeletionQuestion() { return preview == null ? "이 일정을 삭제할까요?" : preview().Question; }

            internal void AddScope(PlannerStore planner, PlannerAppointment series, DateTime occurrence, FrameworkElement repeatFields)
            {
                scopePicker = Combo();
                foreach (var option in new[] { "이번 회차만", "이번 회차와 이후", "전체 회차" }) scopePicker.Items.Add(option);
                scopePicker.SelectedIndex = 0;
                AutomationProperties.SetName(scopePicker, "수정·삭제 적용 범위");
                scopePicker.ToolTip = "적용 범위 선택 (Alt+R)";
                var section = new StackPanel { Margin = new Thickness(0,6,0,0) };
                var row = new DockPanel();
                var caption = Ui.Text("적용 범위",12,Ui.Dim,true);
                caption.Margin = new Thickness(0,0,12,0);
                DockPanel.SetDock(caption,Dock.Left);
                row.Children.Add(caption);
                row.Children.Add(scopePicker);
                section.Children.Add(row);
                var dates = Ui.Text("",13,Ui.Ink,true);
                dates.Margin = new Thickness(0,4,0,0);
                dates.TextWrapping = TextWrapping.Wrap;
                dates.ToolTip = "저장하거나 삭제할 기존 회차의 날짜";
                AutomationProperties.SetName(dates,"적용할 회차");
                section.Children.Add(dates);
                var detail = Ui.Text("",11,Ui.Dim);
                detail.TextWrapping = TextWrapping.Wrap;
                AutomationProperties.SetName(detail,"회차 예외와 시간대");
                section.Children.Add(detail);
                footer.Children.Insert(0,new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0,1,0,0), Child = section });
                preview = () => RepeatScopePreview.For(series,occurrence,Scope,planner.DisplayZone);
                Action refresh = delegate {
                    bool current = planner.Appointment(series.Id) == series;
                    scopePicker.IsEnabled = current;
                    repeatFields.IsEnabled = current && Scope != RepeatScope.One;
                    if (!current)
                    {
                        dates.Text = "이 회차가 변경됐습니다. 달력에서 다시 열어 주세요.";
                        detail.Visibility = Visibility.Collapsed;
                        return;
                    }
                    var selected = preview();
                    dates.Text = selected.Dates;
                    detail.Text = selected.Detail;
                    detail.Visibility = selected.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                };
                scopePicker.SelectionChanged += delegate { refresh(); };
                EventHandler changed = delegate { refresh(); };
                planner.Changed += changed;
                window.Closed += delegate { planner.Changed -= changed; };
                window.PreviewKeyDown += delegate(object sender,KeyEventArgs e) {
                    if (e.Key == Key.System && e.SystemKey == Key.R && Keyboard.Modifiers == ModifierKeys.Alt && scopePicker.IsEnabled)
                    { e.Handled = true; scopePicker.Focus(); scopePicker.IsDropDownOpen = true; }
                };
                refresh();
            }

            internal void AddRow(UIElement row) { fields.Children.Add(row); }

            internal void Add(string label, Control control)
            {
                Add(label, (UIElement)control);
            }

            internal CheckBox WeekChoice(DatePicker date, bool originallyUnscheduled)
            {
                var check = new CheckBox { Content = "이 주에 예정 · 요일 미정", IsChecked = originallyUnscheduled,
                    Foreground = Ui.Dim, Margin = new Thickness(0,4,0,3) };
                if (originallyUnscheduled) fields.Children.Add(check);
                date.SelectedDateChanged += delegate { check.IsChecked = false; };
                return check;
            }

            internal void Add(string label, UIElement element)
            {
                var caption = Ui.Text(label, 11, Ui.Dim);
                caption.Margin = new Thickness(0, 4, 0, 4);
                fields.Children.Add(caption);
                fields.Children.Add(element);
            }

            internal TextBox Text(string label, string current, bool multiline = false)
            {
                var box = Input(label, current);
                if (multiline)
                {
                    box.AcceptsReturn = true;
                    box.TextWrapping = TextWrapping.Wrap;
                    box.MinHeight = 53;
                    box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                }
                Add(label, box);
                return box;
            }

            internal DatePicker Date(string label, DateTime? current)
            {
                var picker = Picker(current);
                AutomationProperties.SetName(picker, label);
                Add(label, picker);
                return picker;
            }

            internal void AddClassifications(WorkCategory current, DesignActivity activity, params WorkCategory[] choices)
            {
                foreach (var choice in choices)
                    categories.Items.Add(new ComboBoxItem { Content = WorkClassification.Label(choice), Tag = choice });
                categories.SelectedIndex = Math.Max(0, Array.IndexOf(choices, current));
                foreach (DesignActivity value in Enum.GetValues(typeof(DesignActivity)))
                {
                    var label = value == DesignActivity.Automatic ? "제목에서 인식" :
                        value == DesignActivity.General ? "일반" : WorkClassification.ActivityLabel(value);
                    activities.Items.Add(new ComboBoxItem { Content = label, Tag = value });
                }
                activities.SelectedValue = activity;
                if (activities.SelectedIndex < 0) activities.SelectedIndex = 0;
                AutomationProperties.SetName(categories, "분류");
                AutomationProperties.SetName(activities, "업무 구분");
                var pair = new UniformPair();
                pair.Add("분류", categories);
                pair.Add("업무 구분", activities);
                fields.Children.Add(pair);
            }

            internal static TextBox Input(string label, string current)
            {
                var box = new TextBox
                {
                    Text = current ?? "", Padding = new Thickness(8, 5, 8, 5),
                    Background = Ui.Raised, Foreground = Ui.Ink, BorderBrush = Ui.Line, FontSize = 13
                };
                AutomationProperties.SetName(box, label);
                return box;
            }

            internal void Run(TextBox focus, Action save, Action delete, Func<string> deletionQuestion = null)
            {
                var saveButton = Ui.Button("저장", delegate { Apply(save); }, Ui.Accent, Ui.AccentInk);
                saveButton.IsDefault = true;
                if (scopePicker != null) saveButton.SetBinding(UIElement.IsEnabledProperty,new Binding("IsEnabled") { Source = scopePicker });
                actions.Children.Add(saveButton);
                var cancel = Ui.Button("닫기", delegate { window.Close(); }, Ui.Raised, Ui.Ink);
                cancel.Margin = new Thickness(7, 0, 0, 0);
                actions.Children.Add(cancel);
                if (delete != null)
                {
                    var drop = Ui.Button("삭제", delegate
                    {
                        string question;
                        try { question = deletionQuestion == null ? "이 할 일을 삭제할까요?" : deletionQuestion(); }
                        catch (PlannerInputException e) { error.Text = e.Message; return; }
                        if (MessageBox.Show(window, question + "\n\n삭제 후 30일 동안 상단 되돌리기에서 복구할 수 있습니다.", window.Title,
                            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                            Apply(delete);
                    }, null, Ui.Dim);
                    drop.Margin = new Thickness(7, 0, 0, 0);
                    if (scopePicker != null) drop.SetBinding(UIElement.IsEnabledProperty,new Binding("IsEnabled") { Source = scopePicker });
                    actions.Children.Add(drop);
                }
                window.Loaded += delegate { Keyboard.Focus(focus); focus.SelectAll(); };
                window.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape && !e.Handled)
                    {
                        e.Handled = true;
                        if (scopePicker != null && scopePicker.IsDropDownOpen) scopePicker.IsDropDownOpen = false;
                        else window.Close();
                    }
                };
                window.Show();
            }

            private void Apply(Action operation)
            {
                try { operation(); window.Close(); }
                catch (PlannerInputException e) { error.Text = e.Message; }
                catch (IOException) { error.Text = "이 PC에 저장하지 못했어요."; }
                catch (UnauthorizedAccessException) { error.Text = "데이터 폴더에 저장할 권한이 없어요."; }
            }
        }

        private sealed class UniformPair : System.Windows.Controls.Primitives.UniformGrid
        {
            internal UniformPair() { Columns = 2; }

            internal void Add(string name, Control input)
            {
                var panel = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
                var caption = Ui.Text(name, 10, Ui.Dim);
                caption.Margin = new Thickness(0, 0, 0, 4);
                panel.Children.Add(caption);
                panel.Children.Add(input);
                Children.Add(panel);
            }
        }
    }
}
