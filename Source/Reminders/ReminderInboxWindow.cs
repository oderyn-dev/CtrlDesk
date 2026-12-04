using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CtrlDesk
{
    internal sealed class ReminderInboxWindow : Window
    {
        private readonly ReminderClock clock;
        private readonly ListBox items;
        private readonly TextBlock empty = Ui.Text("", 14, Ui.Dim);
        private readonly TextBlock status = Ui.Text("", 12, Ui.Accent);
        private readonly Button snooze, dismiss;
        private readonly StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal };
        private string[] contents;

        internal ReminderInboxWindow(ReminderClock clock)
        {
            this.clock = clock;
            Title = "받은 알림 · CtrlDesk";
            Width = Math.Min(392, SystemParameters.WorkArea.Width);
            Height = Math.Min(344, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(292, Width);
            MinHeight = Math.Min(220, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Surface;
            Foreground = Ui.Ink;
            FontFamily = Ui.Typeface;
            Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            var layout = new DockPanel { Margin = new Thickness(14) };
            var footer = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            status.TextWrapping = TextWrapping.Wrap;
            status.Visibility = Visibility.Collapsed;
            status.Margin = new Thickness(0, 0, 0, 6);
            footer.Children.Add(status);
            snooze = Ui.Button("10분 미루기", delegate { Apply(true); }, Ui.Accent, Ui.AccentInk);
            dismiss = Ui.Button("알림 해제", delegate { Apply(false); }, Ui.Raised, Ui.Ink);
            dismiss.Margin = new Thickness(6, 0, 0, 0);
            actions.Children.Add(snooze);
            actions.Children.Add(dismiss);
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            var body = new Grid();
            items = new ListBox { Background = Ui.Surface, BorderThickness = new Thickness(0), Foreground = Ui.Ink,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, ItemContainerStyle = Ui.SelectableListRowStyle() };
            ScrollViewer.SetHorizontalScrollBarVisibility(items, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(items, "받은 알림 목록");
            AutomationProperties.SetHelpText(items, "방향키로 알림을 선택하고 Enter로 10분 미룹니다.");
            items.SelectionChanged += delegate { UpdateButtons(); };
            items.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter && snooze.IsEnabled) { e.Handled = true; Apply(true); }
            };
            empty.VerticalAlignment = VerticalAlignment.Top;
            empty.Margin = new Thickness(4, 8, 4, 0);
            empty.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(items);
            body.Children.Add(empty);
            layout.Children.Add(body);
            Content = layout;
            Refresh();
            Activated += delegate { Refresh(); };
            ContentRendered += delegate { if (items.SelectedItem != null) ((ListBoxItem)items.SelectedItem).Focus(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
            clock.Changed += OnChanged;
            Closed += delegate { clock.Changed -= OnChanged; };
        }

        private ReceivedReminder Selected
        {
            get { var choice = items.SelectedItem as ListBoxItem; return choice == null ? null : (ReceivedReminder)choice.Tag; }
        }

        private void OnChanged(object sender, EventArgs args)
        {
            status.Text = "";
            status.Visibility = Visibility.Collapsed;
            Refresh();
        }

        internal void Refresh()
        {
            var now = clock.Now;
            var rows = clock.Inbox(now);
            var captions = rows.Select(r => Caption(r, now)).ToArray();
            var next = rows.Select((r, i) => r.Key + "\n" + r.Entry.Title + "\n" + captions[i]).ToArray();
            empty.Text = !clock.EnsureLoaded() ? "알림 기록을 읽을 수 없습니다. 잠시 후 다시 확인하세요." : clock.Settings.Lead == 0 ? "일정 알림이 꺼져 있습니다." : "최근 24시간 내에 받은 알림이 없습니다.";
            if (contents != null && contents.SequenceEqual(next)) return;
            var selected = Selected;
            var focused = items.IsKeyboardFocusWithin;
            contents = next;
            items.Items.Clear();
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var body = new StackPanel();
                var title = Ui.Text(row.Entry.Title, 15, Ui.Ink, true);
                title.TextWrapping = TextWrapping.Wrap;
                var detail = Ui.Text(captions[i], 12, row.SnoozeUntilUtc > 0 ? Ui.Accent : Ui.Dim);
                detail.TextWrapping = TextWrapping.Wrap;
                detail.Margin = new Thickness(0, 3, 0, 0);
                body.Children.Add(title);
                body.Children.Add(detail);
                var choice = new ListBoxItem { Content = body, Tag = row };
                AutomationProperties.SetName(choice, row.Entry.Title + " · " + captions[i]);
                items.Items.Add(choice);
            }
            if (rows.Length > 0)
            {
                items.SelectedIndex = selected == null ? 0 : Array.FindIndex(rows, r => r.Key == selected.Key);
                if (focused && items.SelectedItem != null) ((ListBoxItem)items.SelectedItem).Focus();
            }
            empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            actions.Visibility = rows.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            UpdateButtons();
        }

        private static string Caption(ReceivedReminder row, DateTimeOffset now)
        {
            var start = row.Entry.Start;
            var when = start.ToString(start.Date == now.Date ? "오늘 HH:mm" : "M월 d일 HH:mm");
            if (row.SnoozeUntilUtc > 0)
            {
                var again = new DateTimeOffset(row.SnoozeUntilUtc, TimeSpan.Zero).ToOffset(now.Offset);
                if (again.Date == start.Date && again.Hour == start.Hour && again.Minute == start.Minute) return when + " 다시 알림";
                when += "   ·   " + again.ToString(again.Date == now.Date ? "HH:mm" : "M/d HH:mm") + " 다시 알림";
            }
            return when;
        }

        private void UpdateButtons()
        {
            var row = Selected;
            snooze.IsEnabled = row != null && row.SnoozeUntilUtc == 0;
            dismiss.IsEnabled = row != null;
        }

        private void Apply(bool delay)
        {
            var row = Selected;
            if (row == null) return;
            try
            {
                var index = items.SelectedIndex;
                if (!clock.ChangeReminder(row.Key, delay, clock.Now))
                {
                    Refresh();
                    Feedback("이미 처리되었거나 일정이 변경됐습니다.", false);
                    return;
                }
                if (!delay && items.Items.Count > 0)
                {
                    items.SelectedIndex = Math.Min(index, items.Items.Count - 1);
                    ((ListBoxItem)items.SelectedItem).Focus();
                }
            }
            catch (IOException) { Feedback("저장하지 못했습니다. 잠시 후 다시 시도하세요.", true); }
            catch (UnauthorizedAccessException) { Feedback("데이터 폴더의 쓰기 권한을 확인하세요.", true); }
        }

        private void Feedback(string message, bool failed)
        {
            status.Text = message;
            status.Foreground = failed ? Ui.Sunday : Ui.Dim;
            status.Visibility = Visibility.Visible;
        }
    }
}
