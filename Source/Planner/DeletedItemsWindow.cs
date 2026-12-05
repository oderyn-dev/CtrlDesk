using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace CtrlDesk
{
    internal sealed class DeletedItemsWindow : Window
    {
        private readonly PlannerStore planner;
        private readonly DesktopPreferences preferences;
        private readonly StackPanel rows = new StackPanel();
        private readonly TextBlock range = Ui.Text("", 12, Ui.Dim);
        private readonly TextBlock status = Ui.Text("", 12, Ui.Accent);
        private readonly Button close;
        private CalendarAudience audience;
        private string[] displayedTokens;

        internal DeletedItemsWindow(PlannerStore planner, DesktopPreferences preferences)
        {
            this.planner = planner;
            this.preferences = preferences;
            audience = preferences.Size.Audience;
            Title = "최근 삭제한 항목 · CtrlDesk";
            Width = Math.Min(436, SystemParameters.WorkArea.Width);
            Height = Math.Min(380, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(300, Width);
            MinHeight = Math.Min(240, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.Surface;
            Foreground = Ui.Ink;
            FontFamily = Ui.Typeface;
            Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            var layout = new DockPanel { Margin = new Thickness(18, 12, 18, 12) };
            range.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(range, Dock.Top);
            layout.Children.Add(range);
            var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            close = Ui.Button("닫기", delegate { Close(); }, Ui.Raised, Ui.Ink);
            DockPanel.SetDock(close, Dock.Right);
            footer.Children.Add(close);
            status.TextWrapping = TextWrapping.Wrap;
            status.Margin = new Thickness(0, 0, 10, 0);
            footer.Children.Add(status);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            layout.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Content = layout;
            RefreshRows();
            Activated += delegate { RefreshRows(); };
            ContentRendered += delegate { FocusRow(0); };
            KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
            planner.Changed += DataChanged;
            preferences.Changed += ViewChanged;
            Closed += delegate { planner.Changed -= DataChanged; preferences.Changed -= ViewChanged; };
        }

        private void DataChanged(object sender, EventArgs args)
        {
            RefreshRows();
        }

        private void ViewChanged(object sender, EventArgs args)
        {
            if (audience == preferences.Size.Audience) return;
            audience = preferences.Size.Audience;
            status.Text = "";
            RefreshRows();
        }

        private void RefreshRows()
        {
            var items = planner.RecentlyDeleted(audience);
            range.Text = CalendarVisibility.Label(audience) + " 일정·할 일   ·   최근 30일";
            var tokens = items.Select(item => item.Token).ToArray();
            if (displayedTokens != null && displayedTokens.SequenceEqual(tokens)) return;
            displayedTokens = tokens;
            rows.Children.Clear();
            foreach (var item in items)
            {
                var line = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
                var button = Ui.Button("복구", delegate { Restore(item); }, Ui.Raised, Ui.Accent);
                button.Tag = item.Token;
                button.VerticalAlignment = VerticalAlignment.Center;
                button.Margin = new Thickness(10, 0, 0, 0);
                button.ToolTip = "삭제한 시각  " + new DateTime(item.RemovedUtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy.MM.dd HH:mm");
                AutomationProperties.SetName(button, item.Title + " 복구");
                AutomationProperties.SetHelpText(button, item.Caption + " · " + button.ToolTip);
                DockPanel.SetDock(button, Dock.Right);
                line.Children.Add(button);
                var label = new StackPanel();
                var title = Ui.Text(item.Title, 15, Ui.Ink, true);
                title.TextWrapping = TextWrapping.Wrap;
                var when = Ui.Text(item.Caption, 12, Ui.Dim);
                when.Margin = new Thickness(0, 3, 0, 0);
                when.TextWrapping = TextWrapping.Wrap;
                label.Children.Add(title);
                label.Children.Add(when);
                line.Children.Add(label);
                rows.Children.Add(new Border { Child = line, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1) });
            }
            if (items.Length == 0)
            {
                var empty = Ui.Text("최근 30일 동안 삭제한 항목이 없습니다.", 14, Ui.Dim);
                empty.Margin = new Thickness(0, 12, 0, 0);
                empty.TextWrapping = TextWrapping.Wrap;
                rows.Children.Add(empty);
            }
        }

        private void Restore(DeletedPlannerItem item)
        {
            var index = Array.FindIndex(planner.RecentlyDeleted(audience), r => r.Token == item.Token);
            try
            {
                var restored = planner.RestoreDeleted(item.Token, audience);
                if (!restored) RefreshRows();
                status.Foreground = Ui.Accent;
                status.Text = restored ? "복구했습니다." : "이미 처리되었거나 보관 기간이 지난 항목입니다.";
                FocusRow(index);
            }
            catch (PlannerInputException error) { ShowError(error.Message); }
            catch (IOException) { ShowError("저장하지 못했습니다. 잠시 후 다시 복구하세요."); }
            catch (UnauthorizedAccessException) { ShowError("데이터 폴더의 쓰기 권한을 확인한 뒤 다시 복구하세요."); }
        }

        private void FocusRow(int index)
        {
            var entries = rows.Children.OfType<Border>().ToArray();
            if (entries.Length == 0) { close.Focus(); return; }
            var row = (DockPanel)entries[Math.Max(0, Math.Min(index, entries.Length - 1))].Child;
            var button = row.Children.OfType<Button>().First();
            button.Focus();
            button.BringIntoView();
        }

        private void ShowError(string message)
        {
            status.Foreground = Ui.Sunday;
            status.Text = message;
        }
    }
}
