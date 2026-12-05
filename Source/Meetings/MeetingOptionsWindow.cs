using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CtrlDesk
{
    internal sealed class MeetingOptionsWindow : Window
    {
        private readonly Func<DateTime[]> available;
        private readonly Func<string> problem;
        private readonly StackPanel list = new StackPanel();
        private readonly ScrollViewer scroll;
        private readonly TextBlock count = Ui.Text("", 12, Ui.Dim);
        private readonly TextBlock message = Ui.Text("", 12, Ui.Ink);
        private readonly Button copy, more;
        private bool showAll;
        private readonly HashSet<DateTime> selected = new HashSet<DateTime>();
        private DateTime[] shown;
        private string lastProblem;
        private bool review;
        internal Action<string> CopyText = Clipboard.SetText;

        internal MeetingOptionsWindow(DateTime day, Func<DateTime[]> available, Func<string> problem)
        {
            this.available = available;
            this.problem = problem;
            Title = "30분 회의 후보 · CtrlDesk";
            Width = Math.Min(430, SystemParameters.WorkArea.Width);
            Height = Math.Min(475, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(315, Width);
            MinHeight = Math.Min(305, Height);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Ui.Surface;
            Foreground = Ui.Ink;
            FontFamily = Ui.Typeface;
            Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            var layout = new DockPanel { Margin = new Thickness(16,12,16,12) };
            var head = new StackPanel();
            var titleRow = new DockPanel();
            more = Ui.Button("모든 시간 보기", delegate {
                showAll = !showAll; more.Content = showAll ? "간략히 보기" : "모든 시간 보기";
                shown = null; Refresh();
            }, Ui.Raised, Ui.Ink);
            more.ToolTip = "날짜별 이른 시간·중간 시간·늦은 시간 또는 모든 후보를 표시합니다.";
            more.HorizontalAlignment = HorizontalAlignment.Right;
            DockPanel.SetDock(more, Dock.Right);
            titleRow.Children.Add(more);
            titleRow.Children.Add(Ui.Text("박닌 · 서울",19,Ui.Ink,true));
            head.Children.Add(titleRow);
            var dates = day.ToString("yyyy.M.d", CultureInfo.InvariantCulture) + " – " +
                day.AddDays(MeetingOptions.Days - 1).ToString(day.Year == day.AddDays(MeetingOptions.Days - 1).Year ? "M.d" : "yyyy.M.d", CultureInfo.InvariantCulture);
            head.Children.Add(Ui.Text(dates + "  ·  30분", 13, Ui.Ink));
            var basis = Ui.Text("두 근무지의 근무시간과 이 PC에 불러온 내 일정 기준", 12, Ui.Dim);
            basis.Margin = new Thickness(0,3,0,9);
            basis.TextWrapping = TextWrapping.Wrap;
            head.Children.Add(basis);
            head.Children.Add(Columns("박닌  ICT", "서울  KST", true));
            DockPanel.SetDock(head, Dock.Top);
            layout.Children.Add(head);
            var foot = new StackPanel();
            message.TextWrapping = TextWrapping.Wrap;
            message.Margin = new Thickness(0,2,0,3);
            foot.Children.Add(message);
            var actions = new DockPanel { LastChildFill = false };
            count.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(count, Dock.Left);
            actions.Children.Add(count);
            copy = Ui.Button("후보 복사", delegate { CopySelection(); }, Ui.Accent, Ui.Surface);
            copy.IsDefault = true;
            copy.IsEnabledChanged += delegate { copy.Opacity = copy.IsEnabled ? 1 : 0.45; };
            DockPanel.SetDock(copy, Dock.Right);
            actions.Children.Add(copy);
            var close = Ui.Button("닫기", delegate { Close(); }, Ui.Raised, Ui.Ink);
            close.Margin = new Thickness(0,0,7,0);
            DockPanel.SetDock(close, Dock.Right);
            actions.Children.Add(close);
            foot.Children.Add(actions);
            DockPanel.SetDock(foot, Dock.Bottom);
            layout.Children.Add(foot);
            scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            layout.Children.Add(scroll);
            Content = layout;
            Loaded += delegate { Refresh(); FocusFirst(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
            var copyCommand = new CommandBinding(ApplicationCommands.Copy, delegate { CopySelection(); },
                delegate(object sender, CanExecuteRoutedEventArgs e) { e.CanExecute = selected.Count > 0; e.Handled = true; });
            CommandBindings.Add(copyCommand);
        }

        private static Grid Columns(string vn, string kr, bool header)
        {
            var grid = new Grid { Margin = new Thickness(header ? 22 : 3,2,0,2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var left = Ui.Text(vn, header ? 12 : 14, header ? Ui.Dim : Ui.Ink, header);
            var right = Ui.Text(kr, header ? 12 : 14, header ? Ui.Dim : Ui.Ink, header);
            Grid.SetColumn(right,1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            return grid;
        }

        private void FocusFirst()
        {
            var first = list.Children.OfType<CheckBox>().FirstOrDefault();
            if (first != null) first.Focus();
        }

        internal void Refresh()
        {
            var error = problem();
            var latest = error == null ? available() : new DateTime[0];
            if (shown != null && shown.SequenceEqual(latest) && error == lastProblem) return;
            var focused = Keyboard.FocusedElement as CheckBox;
            var focusTime = focused != null && focused.Tag is DateTime ? (DateTime?)focused.Tag : null;
            var offset = scroll.VerticalOffset;
            var valid = new HashSet<DateTime>(latest);
            var lost = selected.RemoveWhere(s => !valid.Contains(s)) > 0;
            shown = latest;
            lastProblem = error;
            if (lost) review = true;
            list.Children.Clear();
            string previousDate = null;
            var dates = latest.GroupBy(t => MeetingOptions.Vietnam.Local(t).Date).ToArray();
            more.Visibility = dates.Any(g => g.Count() > 3) ? Visibility.Visible : Visibility.Collapsed;
            var displayed = showAll ? latest : dates.SelectMany(g => {
                var times = g.ToArray();
                return times.Where((t, i) => i == 0 || i == times.Length / 2 || i == times.Length - 1 || selected.Contains(t));
            });
            foreach (var utc in displayed)
            {
                string date = MeetingOptions.DateLabel(utc);
                if (date != previousDate)
                {
                    var label = Ui.Text(date, 13, Ui.Accent, true);
                    label.Margin = new Thickness(0,9,0,3);
                    list.Children.Add(label);
                    previousDate = date;
                }
                var option = new CheckBox { Tag = utc, IsChecked = selected.Contains(utc), MinHeight = 29,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
                    Content = Columns(MeetingOptions.Clock(utc, MeetingOptions.Vietnam), MeetingOptions.Clock(utc, MeetingOptions.Korea), false) };
                AutomationProperties.SetName(option, MeetingOptions.Share(new[] { utc }));
                option.Checked += ChoiceChanged;
                option.Unchecked += ChoiceChanged;
                list.Children.Add(option);
            }
            if (latest.Length == 0)
            {
                var empty = Ui.Text(error ?? "이 기간에는 두 곳 모두 비는 30분이 없습니다. 달력에서 다른 날짜를 선택하세요.", 14, Ui.Ink);
                empty.TextWrapping = TextWrapping.Wrap;
                empty.Margin = new Thickness(0,15,0,6);
                list.Children.Add(empty);
            }
            message.Text = review && latest.Length > 0 ? "선택한 시간이 바뀌었습니다. 남은 후보를 확인하세요." : "";
            UpdateCount();
            scroll.ScrollToVerticalOffset(offset);
            if (focusTime.HasValue)
            {
                var restored = list.Children.OfType<CheckBox>().FirstOrDefault(c => Equals(c.Tag, focusTime.Value));
                if (restored != null) restored.Focus();
                else FocusFirst();
            }
        }

        private void ChoiceChanged(object sender, RoutedEventArgs args)
        {
            var option = (CheckBox)sender;
            var utc = (DateTime)option.Tag;
            if (option.IsChecked == true) selected.Add(utc);
            else selected.Remove(utc);
            review = false;
            message.Text = "";
            UpdateCount();
        }

        private void UpdateCount()
        {
            count.Text = selected.Count == 0 ? "시간을 선택하세요" : selected.Count + "개 선택";
            copy.IsEnabled = selected.Count > 0;
        }

        private void CopySelection()
        {
            Refresh();
            if (selected.Count == 0) return;
            if (review)
            {
                review = false;
                message.Text = "선택이 변경되었습니다. 남은 " + selected.Count + "개를 복사하려면 다시 누르세요.";
                return;
            }
            try { CopyText(MeetingOptions.Share(selected)); message.Text = selected.Count + "개 후보를 복사했습니다."; }
            catch (ExternalException) { message.Text = "클립보드가 사용 중입니다. 잠시 후 다시 복사하세요."; }
        }
    }
}
