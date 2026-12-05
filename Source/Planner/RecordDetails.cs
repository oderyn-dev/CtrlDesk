using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CtrlDesk
{
    internal static class RecordDetails
    {
        internal static void Show(Window parent, CalendarEntry entry, DesktopPreferences preferences, PlannerStore planner=null)
        {
            var source=entry.Calendar+" · 읽기 전용";
            var title=entry.Title;
            var caption=UnifiedSearch.Join(entry.DateLabel, entry.Calendar,entry.Location);
            var content=entry.Description;
            var bounds = DesktopLayout.Search(SystemParameters.WorkArea, preferences.Size, 386);
            var window = new Window
            {
                Title = source, Width = bounds.Width, Height = bounds.Height,
                Left = bounds.Left, Top = bounds.Top, WindowStartupLocation = WindowStartupLocation.Manual,
                WindowStyle = WindowStyle.ToolWindow, ResizeMode = ResizeMode.CanResizeWithGrip,
                Background = Ui.Surface, FontFamily = Ui.Typeface
            };
            if (parent != null && parent.IsVisible)
            {
                window.Owner = parent;
                window.ShowInTaskbar = false;
            }
            var panel = new DockPanel { Margin = new Thickness(19) };
            if (planner!=null)
            {
                var copy=Ui.Button("내 일정으로 복사",null,Ui.Raised,Ui.Accent);
                copy.Click+=delegate {
                    try {
                        var last=entry.AllDay && entry.End>entry.Start ? entry.End.AddTicks(-1) : entry.End;
                        planner.Save(new PlannerAppointment{Title=entry.Title,Day=PlannerStore.DayKey(entry.Start),
                            EndDay=last.Date>entry.Start.Date?PlannerStore.DayKey(last):null,StartsAt=entry.AllDay?null:entry.Start.ToString("HH:mm"),
                            EndsAt=entry.AllDay?null:entry.End.ToString("HH:mm"),Place=entry.Location,Notes=UnifiedSearch.Join(entry.Description,"원본 "+entry.Calendar)});
                        copy.Content="내 일정에 복사됨";
                        copy.IsEnabled=false;
                    } catch(Exception e){copy.Content=e.Message;}
                };
                DockPanel.SetDock(copy,Dock.Bottom);
                panel.Children.Add(copy);
            }
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var titleText = Ui.Text(title, 21, Ui.Ink, true);
            titleText.TextWrapping = TextWrapping.Wrap;
            head.Children.Add(titleText);
            var context = Ui.Text(caption, 12, Ui.Accent);
            context.TextWrapping = TextWrapping.Wrap;
            context.Margin = new Thickness(0, 8, 0, 0);
            head.Children.Add(context);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);
            var body = new TextBox
            {
                Text = content ?? "", IsReadOnly = true, BorderThickness = new Thickness(0),
                Background = Brushes.Transparent, Foreground = Ui.Dim, FontSize = 13,
                TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            panel.Children.Add(body);
            window.Content = panel;
            window.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) window.Close();
            };
            window.Show();
        }
    }
}
