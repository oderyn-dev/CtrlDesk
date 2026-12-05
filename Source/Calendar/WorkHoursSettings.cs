using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CtrlDesk
{
    internal sealed class WorkHoursSettings : StackPanel
    {
        private readonly DesktopPreferences prefs;
        private readonly WorkPattern[] drafts;
        private readonly ComboBox place;
        private readonly TextBlock clock = Ui.Text("", 12, Ui.Dim);
        private readonly TextBlock status = Ui.Text("", 12, Ui.Dim);
        private readonly CheckBox[] weekdays = new CheckBox[7];
        private readonly TextBox start = CalculatorUi.Input("근무 시작", "");
        private readonly TextBox end = CalculatorUi.Input("근무 종료", "");
        private readonly TextBox lunch = CalculatorUi.Input("점심 시작", "");
        private readonly TextBox back = CalculatorUi.Input("점심 종료", "");
        private readonly DatePicker date = FormControls.Date(DateTime.Today);
        private readonly WrapPanel exceptions = new WrapPanel();
        private bool loading;
        private int editing;
        internal bool Edited { get; private set; }

        internal WorkHoursSettings(DesktopPreferences prefs)
        {
            this.prefs = prefs;
            var s = prefs.Size;
            drafts = new[] { (s.HomeHours ?? new WorkPattern()).Copy(), (s.TravelHours ?? new WorkPattern()).Copy() };
            place = CalculatorUi.Choice("근무 지역", 0, "기본 근무지", "출장지");
            Children.Add(place);
            clock.Margin = new Thickness(0,4,0,8);
            clock.TextWrapping = TextWrapping.Wrap;
            Children.Add(clock);
            Children.Add(Ui.Text("근무 요일", 12, Ui.Dim));
            var days = new WrapPanel { Margin = new Thickness(0,4,0,5) };
            for (int n=0; n<7; n++)
            {
                int day = (n + 1) % 7;
                var check = weekdays[day] = new CheckBox { Content = "일월화수목금토"[day].ToString(),
                    Foreground = Ui.Ink, Margin = new Thickness(0,1,7,2), VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(check, check.Content + "요일 근무");
                check.Checked += Changed;
                check.Unchecked += Changed;
                days.Children.Add(check);
            }
            Children.Add(days);
            Children.Add(CalculatorUi.Row(CalculatorUi.Field("출근", start), CalculatorUi.Field("퇴근", end)));
            Children.Add(CalculatorUi.Row(CalculatorUi.Field("점심 시작", lunch), CalculatorUi.Field("점심 종료", back)));
            foreach (var box in new[] { start, end, lunch, back }) { box.MaxLength = 5; box.TextChanged += Changed; }
            var dates = new StackPanel { Margin = new Thickness(0,5,0,0) };
            AutomationProperties.SetName(date, "근무 예외 날짜");
            date.MaxWidth = 178;
            date.HorizontalAlignment = HorizontalAlignment.Left;
            dates.Children.Add(date);
            var modes = new WrapPanel { Margin = new Thickness(0,4,0,1) };
            foreach (string name in new[] { "이날만 근무", "이날은 휴무", "요일대로" })
            {
                var action = name;
                var b = Ui.Button(name, delegate { SetDay(action); });
                b.Margin = new Thickness(0,0,4,2);
                modes.Children.Add(b);
            }
            dates.Children.Add(modes);
            dates.Children.Add(exceptions);
            var expander = new Expander { Header = "날짜별 근무·휴무", Foreground = Ui.Ink, Content = dates, Margin = new Thickness(0,5,0,0) };
            AutomationProperties.SetName(expander, "날짜별 근무·휴무");
            Children.Add(expander);
            var save = Ui.Button("근무시간 저장", delegate { ApplyChanges(); }, Ui.Accent, Ui.AccentInk);
            save.HorizontalAlignment = HorizontalAlignment.Left;
            save.Margin = new Thickness(0,9,0,3);
            Children.Add(save);
            status.TextWrapping = TextWrapping.Wrap;
            Children.Add(status);
            place.SelectionChanged += delegate {
                if (place.SelectedIndex < 0 || place.SelectedIndex == editing) return;
                ReadFields();
                editing = place.SelectedIndex;
                ShowFields();
            };
            var saveHours = new RoutedCommand();
            InputBindings.Add(new KeyBinding(saveHours, Key.Enter, ModifierKeys.Control));
            CommandBindings.Add(new CommandBinding(saveHours, delegate { ApplyChanges(); }));
            ShowFields();
        }

        private void Changed(object sender, RoutedEventArgs e)
        {
            if (loading) return;
            Edited = true;
            status.Text = "";
        }

        private void ShowFields()
        {
            loading = true;
            var pattern = drafts[editing];
            var city = WeatherCity.Find(editing == 0 ? prefs.Size.HomeCity : prefs.Size.TravelCity);
            clock.Text = (city == null ? "PC 시간" : city.Name + " 현지 시간") + (editing == 1 ? " · 설정한 출장 기간에 적용" : "");
            start.Text = pattern.Start;
            end.Text = pattern.End;
            lunch.Text = pattern.LunchStart;
            back.Text = pattern.LunchEnd;
            for (int i=0; i<7; i++) weekdays[i].IsChecked = (pattern.Days & (1 << i)) != 0;
            DrawDates();
            loading = false;
        }

        private void ReadFields()
        {
            var pattern = drafts[editing];
            pattern.Start = start.Text.Trim();
            pattern.End = end.Text.Trim();
            pattern.LunchStart = lunch.Text.Trim();
            pattern.LunchEnd = back.Text.Trim();
            pattern.Days = 0;
            for (int i=0; i<7; i++) if (weekdays[i].IsChecked == true) pattern.Days |= 1 << i;
        }

        private void SetDay(string action)
        {
            if (!date.SelectedDate.HasValue) { status.Text = "적용할 날짜를 선택하세요."; return; }
            var key = PlannerStore.DayKey(date.SelectedDate.Value);
            var values = drafts[editing].Dates;
            if (action == "요일대로") values.Remove(key);
            else values[key] = action == "이날만 근무";
            Edited = true;
            status.Text = "";
            DrawDates();
        }

        private void DrawDates()
        {
            exceptions.Children.Clear();
            foreach (var pair in drafts[editing].Dates.OrderBy(v => v.Key))
            {
                DateTime day;
                if (!DateTime.TryParseExact(pair.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) continue;
                var selectedDay = day;
                var item = Ui.Button(day.ToString("yy.MM.dd") + (pair.Value ? " 근무" : " 휴무"),
                    delegate { date.SelectedDate = selectedDay; date.Focus(); }, null, Ui.Dim);
                exceptions.Children.Add(item);
            }
        }

        internal bool ApplyChanges()
        {
            ReadFields();
            for (int i=0; i<drafts.Length; i++)
            {
                TimeSpan a,b,c,d;
                var problem = drafts[i].Periods(out a,out b,out c,out d);
                if (problem == null) continue;
                place.SelectedIndex = i;
                status.Text = problem;
                return false;
            }
            if (!prefs.SaveWorkHours(drafts[0], drafts[1])) { status.Text = "설정을 저장하지 못했습니다. 다시 시도하세요."; return false; }
            Edited = false;
            status.Text = "근무시간을 저장했습니다.";
            return true;
        }
    }
}
