using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CtrlDesk
{
    internal sealed partial class CalendarView
    {
        private Border calendarGrid;
        private readonly ScrollViewer alternate = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed };
        private const string MoveFormat = "CtrlDesk.LocalAppointment";
        private CalendarEntry moving;
        private string movingTask;
        internal Action<string, DateTime> AssignTask;
        internal Action<DateTime> DaySelected;
        internal Action ReturnToOverview;
        private InlineEntry dayInput;
        internal Action<string,DateTime,string> OpenWorkspace;
        internal Action<CalendarEntry> EditEntry;
        internal Func<CalendarEntry,DateTime,bool> MoveEntry;
        internal Action<string> InlineSearch;
        private Button audienceButton;

        internal void AttachWorkspace(Action<string,DateTime,string> open, Action<CalendarEntry> edit, Func<CalendarEntry,DateTime,bool> move,
            Action undo, Func<bool> canUndo, Action showDeleted, Func<bool> hasDeleted)
        {
            OpenWorkspace = open;
            EditEntry = edit;
            MoveEntry = move;
            var layout = (DockPanel)Child;
            var bar = new WrapPanel { Margin = new Thickness(0,0,0,6) };
            bar.Children.Add(Ui.Text("CtrlDesk", 15, Ui.Ink, true));
            foreach (var label in new[] { "업무 달력", "업무 진척", "회의록", "자료 이력" })
            {
                var name = label;
                bar.Children.Add(Ui.Button(name, delegate
                {
                    if (name == "업무 달력") { ShowToday(); return; }
                    open(name, SelectedDay, null);
                }, null, name == "업무 달력" ? Ui.Accent : Ui.Dim));
            }
            var audience = audienceButton = Ui.Button(CalendarVisibility.Label(preferences.Size.Audience)+" ▾",null,null,Ui.Accent);
            AutomationProperties.SetName(audience,"표시할 일정 선택");
            audience.Click+=delegate {
                var menu=Ui.Menu();
                foreach(CalendarAudience item in Enum.GetValues(typeof(CalendarAudience)))
                {
                    var choice=item;
                    var option=Ui.MenuAction(CalendarVisibility.Label(item)+" 일정",delegate {
                        var size=preferences.Size.Copy();size.Audience=choice;preferences.Apply(size);preferences.Save();
                    });
                    option.IsCheckable=true;
                    option.IsChecked=choice==preferences.Size.Audience;
                    menu.Items.Add(option);
                }
                menu.PlacementTarget=audience;
                menu.IsOpen=true;
            };
            bar.Children.Add(audience);
            var restore = Ui.IconButton("\uE7A7", "되돌리기", null);
            var restoreMenu = Ui.Menu();
            var recent = Ui.MenuAction("최근 변경 되돌리기", delegate { if (canUndo()) undo(); });
            var deleted = Ui.MenuAction("최근 삭제한 항목", delegate { showDeleted(); });
            restoreMenu.Items.Add(recent);
            restoreMenu.Items.Add(deleted);
            restore.ContextMenu = restoreMenu;
            restore.Click += delegate
            {
                if (!hasDeleted()) { if (canUndo()) undo(); return; }
                if (!canUndo()) { showDeleted(); return; }
                restoreMenu.PlacementTarget = restore;
                restoreMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                restoreMenu.IsOpen = true;
            };
            UpdateUndo = delegate
            {
                recent.IsEnabled = canUndo();
                deleted.IsEnabled = hasDeleted();
                restore.IsEnabled = recent.IsEnabled || deleted.IsEnabled;
                restore.ToolTip = deleted.IsEnabled ? "되돌리기 · 최근 삭제한 항목" : "최근 변경 되돌리기";
            };
            UpdateUndo();
            bar.Children.Add(restore);
            DockPanel.SetDock(bar,Dock.Top);
            layout.Children.Insert(0,bar);
            Render();
        }
        internal Action UpdateUndo;

        private void EnableEntryDrag(Button button, CalendarEntry entry)
        {
            EnableDrag(button, entry, null);
        }

        internal void EnableTaskDrag(Button button, string taskId)
        {
            EnableDrag(button, null, taskId);
        }

        private void EnableDrag(Button button, CalendarEntry entry, string taskId)
        {
            Point start = new Point();
            bool armed = false;
            button.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { start = e.GetPosition(this); armed = true; };
            button.PreviewMouseLeftButtonUp += delegate { armed = false; };
            button.QueryContinueDrag += delegate(object sender, QueryContinueDragEventArgs e)
            {
                if (!e.EscapePressed) return;
                e.Action = DragAction.Cancel;
                e.Handled = true;
                EndMove();
            };
            button.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!armed || e.LeftButton != MouseButtonState.Pressed) return;
                var next = e.GetPosition(this);
                if (Math.Abs(next.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(next.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                armed = false;
                moving = entry;
                movingTask = taskId;
                button.ReleaseMouseCapture();
                var data = new DataObject();
                data.SetData(MoveFormat, taskId ?? entry.Id);
                try { DragDrop.DoDragDrop(button, data, DragDropEffects.Move); }
                finally { EndMove(); }
            };
        }

        private void EndMove()
        {
            moving = null;
            movingTask = null;
            SetDropTarget(null);
        }

        private void ChooseView(string name)
        {
            FinishQuickEntry();
            var size = preferences.Size.Copy();
            size.DetailView = name;
            preferences.Apply(size);
            if (!preferences.Save()) ShowNotice("보기 설정을 저장하지 못했습니다.");
        }

        private void RenderAgenda()
        {
            cells.Clear();
            previews.Clear();
            folders.Clear();
            dayInput=null;
            var mode = rangeSettings.DetailView;
            var first = mode == "일" ? SelectedDay.Date : Monday(SelectedDay);
            int days = mode == "일" ? 1 : 7;
            LoadPeriod(first, first.AddDays(days - 1));
            var panel = new StackPanel();
            monthTitle.Text = mode == "일" ? first.ToString("M월 d일 ddd") : first.ToString("M.d") + " – " + first.AddDays(days-1).ToString("M.d");
            rangeButton.Content = mode + " 보기 ▾";
            rangeFooter.Text = monthTitle.Text;
            UpdateTodayCaption(head.ActualWidth >= 840);
            var unit = mode == "일" ? "일" : "주";
            AutomationProperties.SetName(previousPage, "이전 " + unit);
            AutomationProperties.SetName(nextPage, "다음 " + unit);
            if (mode == "주") panel.Children.Add(WeekTimeline(first));
            else
            {
                for (int n = 0; n < days; n++)
                {
                    var d = first.AddDays(n);
                    var dayEvents = EntriesOn(d);
                    var header = Ui.Text(d.ToString("M월 d일 ddd") + (d == today ? "  ·  오늘" : ""), 15, d == today ? Ui.Accent : Ui.Ink, true);
                    header.Margin = new Thickness(4,12,0,4);
                    panel.Children.Add(header);
                    if (mode == "일")
                    {
                        dayInput=new InlineEntry(PlannerStore.DayKey(d) + " 일정 입력", "09:30 설비 회의", "", 30, line => SaveInline(d, line), onInput: text => PreviewZone(text, d));
                        panel.Children.Add(dayInput);
                    }
                    if (dayEvents.Length == 0) panel.Children.Add(Ui.Text("일정 없음",12,Ui.Dim));
                    foreach (var e in dayEvents) panel.Children.Add(EventButton(d, e, EventHeight, true));
                }
            }
            alternate.Content = panel;
            UpdateFooter();
        }

        private Grid WeekTimeline(DateTime monday)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(43) });
            for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var entries = events.Where(e => !e.WeekOnly && e.Start < monday.AddDays(7) && (e.End > monday || e.Start >= monday)).ToArray();
            var timed = entries.Where(e => !e.AllDay).ToArray();
            var lo = Math.Min(8, timed.Select(e => e.Start < monday || e.Start.Date != e.LastDay ? 0 : e.Start.Hour).DefaultIfEmpty(8).Min());
            var hi = Math.Max(18, timed.Select(e => e.Start.Date != e.LastDay || e.End.TimeOfDay == TimeSpan.Zero && e.End > e.Start ? 24 : Math.Min(24,e.End.Hour+1)).DefaultIfEmpty(18).Max());
            const int slot = 42;
            Place(grid,Ui.Text("종일",11,Ui.Dim),1,0);
            for (int h = lo; h < hi; h++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(slot) });
                Place(grid,Ui.Text(h.ToString("00") + ":00",11,Ui.Dim),2+h-lo,0);
            }
            for (var i = 0; i < 7; i++)
            {
                var day = monday.AddDays(i);
                var header = Ui.Button(day.ToString("M.d") + " " + Weekdays[i], delegate { SelectedDay = day; ChooseView("일"); }, null, day == today ? Ui.Accent : Ui.Ink);
                Place(grid,header,0,i+1);
                var all = new StackPanel();
                foreach (var e in entries.Where(e => e.AllDay && e.OccursOn(day))) all.Children.Add(EventButton(day,e,EventHeight,false));
                Place(grid,all,1,i+1);
                var lane = new Grid { Background = day == today ? Ui.CalendarCurrentWeek : Ui.CalendarCell };
                for (int h = lo; h < hi; h++)
                {
                    var line = new Border { Height=1,Background=Ui.CalendarGrid,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,(h-lo)*slot,0,0),IsHitTestVisible=false };
                    lane.Children.Add(line);
                }
                var dayItems = timed.Where(e => e.OccursOn(day)).OrderBy(e => e.Start).ToArray();
                var ends = new List<double>();
                var blocks = new List<Tuple<Button,int>>();
                Action finishGroup = delegate
                {
                    if (blocks.Count == 0) return;
                    var group = new Grid();
                    foreach (var end in ends) group.ColumnDefinitions.Add(new ColumnDefinition());
                    foreach (var block in blocks) { Grid.SetColumn(block.Item1,block.Item2); group.Children.Add(block.Item1); }
                    lane.Children.Add(group);
                    ends.Clear();
                    blocks.Clear();
                };
                foreach (var e in dayItems)
                {
                    var start = Math.Max(lo,(e.Start-day).TotalHours);
                    var stop = Math.Min(hi, Math.Max(start + .45,(e.End-day).TotalHours));
                    if (ends.Count > 0 && ends.Max() <= start) finishGroup();
                    var index = ends.FindIndex(x => x <= start);
                    if (index < 0) { index=ends.Count; ends.Add(stop); } else ends[index] = stop;
                    var item = EventButton(day,e,EventHeight,true);
                    item.Background = Ui.Raised;
                    item.VerticalAlignment = VerticalAlignment.Top;
                    item.Margin = new Thickness(1, Math.Max(0,(start-lo)*slot),1,0);
                    item.Height = Math.Max(18, (stop-start)*slot-1);
                    item.MaxHeight = item.Height;
                    item.MinHeight = Math.Min(18,item.Height);
                    blocks.Add(Tuple.Create(item,index));
                }
                finishGroup();
                var frame = new Border { BorderBrush = Ui.CalendarGrid, BorderThickness = new Thickness(1,0,0,0), Child = lane, ClipToBounds=true };
                Grid.SetRowSpan(frame,hi-lo);
                Place(grid,frame,2,i+1);
            }
            return grid;
        }

        private static void Place(Grid grid, UIElement child, int row, int column)
        { Grid.SetRow(child,row); Grid.SetColumn(child,column); grid.Children.Add(child); }
    }
}
