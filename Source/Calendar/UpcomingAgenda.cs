using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CtrlDesk
{
    internal sealed class UpcomingAgenda : StackPanel
    {
        private readonly Action<CalendarEntry> select;
        private readonly Func<CalendarEntry, bool> isMeeting;
        private readonly bool meetingsOnly;
        private CalendarEntry[] entries = new CalendarEntry[0];
        private DateTime today;
        private readonly bool[] expanded = new bool[2];

        internal UpcomingAgenda(Action<CalendarEntry> select, Func<CalendarEntry, bool> isMeeting, bool meetingsOnly)
        {
            this.select = select;
            this.isMeeting = isMeeting;
            this.meetingsOnly = meetingsOnly;
            Margin = new Thickness(0, 0, 0, 10);
            AutomationProperties.SetName(this, meetingsOnly ? "다음 주 회의" : "이번 주와 다음 주 일정");
        }

        internal void Refresh(CalendarEntry[] appointments, DateTime now)
        {
            if (entries == appointments && today == now.Date) return;
            entries = appointments;
            today = now.Date;
            Draw();
        }

        private void Draw()
        {
            Children.Clear();
            var monday = CalendarView.Monday(today);
            for (var i = meetingsOnly ? 1 : 0; i < 2; i++)
            {
                var week = i;
                var start = monday.AddDays(i * 7);
                var end = start.AddDays(7);
                var from = i == 0 ? today : start;
                var list = entries.Where(e => e.Category != WorkCategory.Note && (e.WeekOnly ? e.Start.Date == start :
                    e.Start < end && (e.End > from || e.Start >= from))).Where(e => i == 0 || isMeeting(e) == meetingsOnly)
                    .OrderBy(e => e.WeekOnly).ThenBy(e => e.Start).ThenBy(e => e.Title).ToArray();
                if (list.Length == 0 && !meetingsOnly) continue;
                var heading = new DockPanel { Margin = new Thickness(1, 9, 1, 3) };
                var count = Ui.Text(list.Length.ToString(), 11, Ui.Faint);
                DockPanel.SetDock(count, Dock.Right);
                heading.Children.Add(count);
                heading.Children.Add(Ui.Text(meetingsOnly ? "다음 주 회의" : i == 0 ? "이번 주 일정" : "다음 주 일정", meetingsOnly ? 15 : 12, Ui.Accent, true));
                Children.Add(heading);
                if (list.Length == 0) Children.Add(Ui.Text("예정된 회의 없음", 11, Ui.Dim));
                var limit = meetingsOnly ? 2 : 3;
                foreach (var item in list.Take(expanded[i] ? list.Length : limit))
                {
                    var entry = item;
                    var day = entry.Start.Date < from ? from : entry.Start.Date;
                    var stamp = Stamp(entry, day);
                    var text = new StackPanel();
                    text.Children.Add(Ui.Text(stamp, 10, Ui.CloudAccent, true));
                    var caption = Ui.Text(entry.Title, 13, Ui.Ink, true);
                    caption.TextWrapping = TextWrapping.Wrap;
                    caption.MaxHeight = 38;
                    caption.TextTrimming = TextTrimming.CharacterEllipsis;
                    text.Children.Add(caption);
                    var button = Ui.Button("", delegate { select(entry); });
                    button.Content = text;
                    button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    button.ToolTip = stamp + "  " + entry.Title;
                    button.Margin = new Thickness(0,1,0,2);
                    button.Padding = new Thickness(6,3,4,3);
                    AutomationProperties.SetName(button, stamp + " " + entry.Title);
                    Children.Add(button);
                }
                if (list.Length > limit && meetingsOnly)
                {
                    var more = Ui.Button("회의 " + (list.Length - limit) + "건 더 보기", null, null, Ui.Dim);
                    more.Click += delegate
                    {
                        var menu = Ui.Menu();
                        foreach (var item in list.Skip(limit))
                        {
                            var other = item;
                            menu.Items.Add(Ui.MenuAction(Stamp(other, other.Start.Date < from ? from : other.Start.Date) + "  " + other.Title, delegate { select(other); }));
                        }
                        menu.PlacementTarget = more;
                        menu.IsOpen = true;
                    };
                    Children.Add(more);
                }
                else if (list.Length > limit) Children.Add(Ui.Button(expanded[i] ? "접기" : "나머지 " + (list.Length - limit) + "개",
                    delegate { expanded[week] = !expanded[week]; Draw(); }, null, Ui.Dim));
            }
        }

        private static string Stamp(CalendarEntry entry, DateTime day)
        {
            var stamp = entry.WeekOnly ? "요일 미정" : day.ToString("M.d") + " " + "일월화수목금토"[(int)day.DayOfWeek];
            if (!entry.AllDay) stamp += "  " + (entry.WeekOnly ? entry.Start.ToString("HH:mm") : entry.TimeOn(day));
            return stamp;
        }
    }
}
