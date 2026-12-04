using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CtrlDesk
{
    internal sealed class PlannerRecoveryWindow : Window
    {
        private readonly PlannerStore planner;
        private readonly DesktopPreferences preferences;
        private CalendarAudience audience;
        private readonly ListBox rows = new ListBox();
        private readonly TextBlock scope = Ui.Text("", 12, Ui.Dim);
        private readonly TextBlock status = Ui.Text("", 12, Ui.Warning);
        private readonly Button restore;
        private readonly Action<string> announce;

        internal PlannerRecoveryWindow(PlannerStore planner, DesktopPreferences preferences, Action<string> announce)
        {
            this.planner = planner;
            this.preferences = preferences;
            this.announce = announce;
            Title = "일정 복구 · CtrlDesk";
            Width = Math.Min(426, SystemParameters.WorkArea.Width);
            Height = Math.Min(365, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(330, Width);
            MinHeight = Math.Min(265, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Surface;
            Foreground = Ui.Ink;
            FontFamily = Ui.Typeface;
            Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            var layout = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            var header = new StackPanel();
            header.Children.Add(Ui.Text("어느 시점으로 복구할까요?", 17, Ui.Ink, true));
            scope.Margin = new Thickness(0, 4, 0, 12);
            scope.TextWrapping = TextWrapping.Wrap;
            header.Children.Add(scope);
            DockPanel.SetDock(header, Dock.Top);
            layout.Children.Add(header);
            var footer = new StackPanel();
            var detail = Ui.Text("전체 달력을 복구하고 손상된 원본은 따로 보관합니다.", 12, Ui.Dim);
            detail.TextWrapping = TextWrapping.Wrap;
            detail.Margin = new Thickness(0, 10, 0, 2);
            footer.Children.Add(detail);
            status.TextWrapping = TextWrapping.Wrap;
            footer.Children.Add(status);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0) };
            var cancel = Ui.Button("취소", delegate { Close(); }, Ui.Raised, Ui.Ink);
            actions.Children.Add(cancel);
            restore = Ui.Button("이 사본으로 복구", delegate { Restore(); }, Ui.Accent, Ui.Surface);
            restore.Margin = new Thickness(8, 0, 0, 0);
            actions.Children.Add(restore);
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            rows.FontFamily = Ui.Typeface;
            rows.Background = Ui.Surface;
            rows.Foreground = Ui.Ink;
            rows.BorderBrush = Ui.Line;
            rows.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(rows, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(rows, "저장된 정상 사본");
            rows.SelectionChanged += delegate { restore.IsEnabled = rows.SelectedIndex >= 0; };
            layout.Children.Add(rows);
            Content = layout;
            LoadRows();
            preferences.Changed += ViewChanged;
            Closed += delegate { preferences.Changed -= ViewChanged; };
            ContentRendered += delegate { if (rows.SelectedItem != null) ((ListBoxItem)rows.SelectedItem).Focus(); else cancel.Focus(); };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
        }

        private void ViewChanged(object sender, EventArgs args)
        {
            if (audience != preferences.Size.Audience) LoadRows();
        }

        private void LoadRows()
        {
            audience = preferences.Size.Audience;
            scope.Text = "이 PC 저장 시각   ·   " + CalendarVisibility.Label(audience) + " 보기의 항목 수";
            var previous = rows.SelectedItem as ListBoxItem;
            var chosen = previous == null ? null : ((PlannerCopy)previous.Tag).Name;
            rows.Items.Clear();
            var copies = planner.RecoveryCopies(audience);
            foreach (var copy in copies)
            {
                var label = new StackPanel { Margin = new Thickness(5, 4, 5, 4) };
                var time = copy.SavedUtc.ToLocalTime().ToString("yyyy.MM.dd (ddd)  HH:mm:ss");
                if (copy == copies[0]) time += "   ·   최신";
                label.Children.Add(Ui.Text(time, 14, Ui.Ink, true));
                label.Children.Add(Ui.Text(copy.Counts, 12, Ui.Dim));
                var item = new ListBoxItem { Content = label, Tag = copy };
                AutomationProperties.SetName(item, time + "  " + copy.Counts);
                rows.Items.Add(item);
            }
            rows.SelectedIndex = copies.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(copies, c => c.Name == chosen));
            restore.IsEnabled = copies.Length > 0;
            status.Text = copies.Length == 0 ? "현재 읽을 수 있는 정상 사본이 없습니다." : "";
        }

        private void Restore()
        {
            var item = rows.SelectedItem as ListBoxItem;
            if (item == null) return;
            try
            {
                var restored = planner.RestorePlanner((PlannerCopy)item.Tag);
                announce(restored ? "선택한 시점으로 일정을 복구했습니다." : "이미 정상인 일정 파일을 다시 읽었습니다.");
                Close();
            }
            catch (PlannerInputException error) { LoadRows(); status.Text = error.Message; }
            catch (IOException) { LoadRows(); status.Text = "파일을 열 수 없습니다. 사용 중인 파일을 닫고 다시 시도하세요."; }
            catch (UnauthorizedAccessException) { LoadRows(); status.Text = "일정 폴더의 쓰기 권한을 확인하고 다시 시도하세요."; }
        }
    }
}
