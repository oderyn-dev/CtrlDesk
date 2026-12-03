using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace WorkCalendar
{
    internal sealed partial class ProjectDesk
    {
        internal Func<string, string> MinutesDestination { get; set; }
        internal Action<string> SendSelectedMinutes { get; set; }

        private void Minutes()
        {
            tabs.Children.Add(Ui.Button("‹  회의 목록", delegate {
                if (MayLeave()) { meetingId = null; Render(); }
            }, null, Ui.Dim));

            var record = planner.WorkMeetingsFor(cloud.Events).FirstOrDefault(m => m.EventId == meetingId);
            var date = record == null ? day : PlannerStore.ParseDay(record.Day);
            var candidates = planner.EventsBetween(day, day).Concat(cloud.Events);
            if (record != null)
                candidates = candidates.Concat(planner.EventsBetween(AppointmentTime.Near(date, -2), AppointmentTime.Near(date, 2)));
            var entry = candidates.FirstOrDefault(e => e.Id == meetingId && CalendarVisibility.Details(CalendarAudience.Work, e));
            if (entry == null && record != null)
                entry = new CalendarEntry { Id = record.EventId, Start = date, End = date, Title = record.Title, AllDay = true, Calendar = "회의 이력" };
            if (entry == null) { Hint("이 날짜의 회의를 찾을 수 없습니다."); return; }

            var note = planner.Meeting(entry);
            Heading(entry.Title);
            var clock = MeetingMinutesWorkbook.Time(entry);
            Hint(UnifiedSearch.Join(entry.Start.ToString("yyyy년 M월 d일 (ddd)", CultureInfo.GetCultureInfo("ko-KR")), clock, entry.Location));
            var agenda = MinutesBox("안건", note.Agenda, 4);
            var decisions = MinutesBox("결정 사항", note.Decisions, 3);
            var actions = MinutesBox("할 일", note.NextActions, 3);
            saveDraft = delegate {
                if (!dirty) return;
                note = planner.SaveMinutes(entry, note, agenda.Text, decisions.Text, actions.Text);
                dirty = false;
            };
            var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            saveMeetingButton = Ui.Button("저장", delegate {
                if (MayLeave()) { status.Foreground = Ui.Accent; status.Text = "회의록을 저장했습니다."; }
            }, Ui.Accent, Ui.AccentInk);
            saveMeetingButton.ToolTip = "회의록 저장 (Ctrl+Enter)";
            AutomationProperties.SetAcceleratorKey(saveMeetingButton, "Ctrl+Enter");
            buttons.Children.Add(saveMeetingButton);
            buttons.Children.Add(ActionButton("Excel로 저장", delegate {
                var name = MeetingMinutesWorkbook.FileName(entry);
                var path = MinutesDestination == null ? ChooseMinutesFile(name) : MinutesDestination(name);
                if (String.IsNullOrEmpty(path)) return;
                saveDraft();
                MeetingMinutesWorkbook.Write(path, entry, note);
                status.Foreground = Ui.Accent; status.Text = Path.GetFileName(path) + " 저장 완료";
            }, status));
            TextBox selectionOwner = null;
            var share = Ui.Button("선택한 글 보내기", delegate {
                if (selectionOwner == null || String.IsNullOrWhiteSpace(selectionOwner.SelectedText)) return;
                var text = selectionOwner.SelectedText;
                if (SendSelectedMinutes != null) SendSelectedMinutes(text);
                else DeviceSyncPanel.Compose(this, DeviceSyncService.Current, text);
            }, null, Ui.Dim);
            share.ToolTip = "안건, 결정 사항 또는 할 일에서 보낼 문장을 선택하세요.";
            ToolTipService.SetShowOnDisabled(share, true);
            share.IsEnabled = false;
            foreach (var field in new[] { agenda, decisions, actions })
            {
                var box = field;
                Action updateSelection = delegate {
                    selectionOwner = box;
                    share.IsEnabled = !String.IsNullOrWhiteSpace(box.SelectedText);
                };
                box.GotKeyboardFocus += delegate { updateSelection(); };
                box.SelectionChanged += delegate { if (box.IsKeyboardFocusWithin || selectionOwner == box) updateSelection(); };
            }
            buttons.Children.Add(share);
            buttons.Children.Add(Ui.Button("도면·회신", delegate {
                if (MayLeave()) { section = "회의·회신"; Render(); }
            }, null, Ui.Dim));
            page.Children.Add(buttons);
            Dispatcher.BeginInvoke(new Action(delegate { if (agenda.IsVisible) Keyboard.Focus(agenda); }),
                System.Windows.Threading.DispatcherPriority.Input);
        }

        private TextBox MinutesBox(string label, string value, int lines)
        {
            var box = new TextBox { Text = value ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                MinLines = lines, MaxLines = lines + 2, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Ui.Raised, Foreground = Ui.Ink, BorderBrush = Ui.Line, Padding = new Thickness(8, 6, 8, 6), FontSize = 14 };
            AutomationProperties.SetName(box, label);
            box.TextChanged += delegate { dirty = true; };
            page.Children.Add(CalculatorUi.Field(label, box));
            return box;
        }

        private string ChooseMinutesFile(string name)
        {
            var dialog = new SaveFileDialog { Title = "회의록을 Excel로 저장", FileName = name, DefaultExt = ".xlsx",
                AddExtension = true, OverwritePrompt = true, Filter = "Excel 통합 문서 (*.xlsx)|*.xlsx" };
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }
    }
}
