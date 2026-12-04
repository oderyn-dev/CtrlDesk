using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CtrlDesk
{
    internal sealed partial class ProjectDesk
    {
        private static string ReviewCaption(MeetingRecord note)
        {
            var state = MeetingReview.Status(note);
            if (!MeetingReview.Pending(note)) return state;
            return UnifiedSearch.Join(state, note.Owner, String.IsNullOrWhiteSpace(note.CheckDay) ? "확인일 미정" : note.CheckDay + " 확인");
        }

        private void AddReviewHistory(MeetingRecord note)
        {
            var history = MeetingReview.History(note);
            if (history.Length == 0) return;
            var rows = new StackPanel();
            foreach (var item in history.Reverse())
            {
                var date = MeetingReview.LocalStamp(item);
                date = date.Length == 0 ? "이전 기록 · 수신 시각 미기록" : "기록 " + date;
                var row = new StackPanel { Margin = new Thickness(2, 5, 2, 6) };
                var title = Ui.Text(MeetingReview.Label(item.Kind) + "   " + date, 13, Ui.Ink, true);
                title.TextWrapping = TextWrapping.Wrap;
                row.Children.Add(title);
                if (!String.IsNullOrEmpty(item.ReceivedAt))
                    row.Children.Add(CalculatorUi.Paragraph("실제 수신   " + MeetingReview.ReceiptLabel(item.ReceivedAt), 12, Ui.Accent));
                if (!String.IsNullOrEmpty(item.Text)) row.Children.Add(CalculatorUi.Paragraph(item.Text, 13, Ui.Ink));
                var detail = UnifiedSearch.Join(String.IsNullOrEmpty(item.Owner) ? null : "다음 담당 " + item.Owner, String.IsNullOrEmpty(item.CheckDay) ? null : "당시 확인일 " + item.CheckDay);
                if (detail.Length > 0) row.Children.Add(CalculatorUi.Paragraph(detail, 12, Ui.Dim));
                var label = MeetingReview.EvidenceLabel(item.Evidence);
                if (label.Length > 0)
                {
                    var pinned = MeetingReview.Match(note, item.Evidence);
                    if (pinned == null) row.Children.Add(CalculatorUi.Paragraph("판본 " + label, 12, Ui.Dim));
                    else
                    {
                        var file = ActionButton(label, () => InspectEvidence(pinned), status);
                        file.HorizontalAlignment = HorizontalAlignment.Left;
                        row.Children.Add(file);
                    }
                }
                rows.Children.Add(row);
            }
            var log = new Expander { Header = "검토 이력  " + history.Length, Content = rows, Foreground = Ui.Ink,
                Margin = new Thickness(0, 7, 0, 8), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(log, "검토 이력");
            page.Children.Add(log);
        }

        private TextBox AddReceiptTime()
        {
            var value = CalculatorUi.Input("실제 수신 일시", "");
            var content = new StackPanel();
            content.Children.Add(value);
            content.Children.Add(CalculatorUi.Paragraph("2026-12-08 또는 2026-12-08 14:20 · PC 현지 시각. 한국 시각은 +09:00을 덧붙이세요.", 12, Ui.Dim));
            var extra = new Expander { Header = "수신 일시 지정", Content = content, Foreground = Ui.Dim, Margin = new Thickness(0, 2, 0, 4) };
            AutomationProperties.SetName(extra, "수신 일시 지정");
            page.Children.Add(extra);
            return value;
        }

        private Grid ReviewFields(MeetingRecord note, out DatePicker due, out ComboBox revision)
        {
            due = FormControls.Date(String.IsNullOrWhiteSpace(note.CheckDay) ? (DateTime?)null : PlannerStore.ParseDay(note.CheckDay));
            AutomationProperties.SetName(due, "다음 회신 확인일");
            revision = CalculatorUi.EditableChoice("검토 판본");
            var pinned = note.Files ?? new MeetingEvidence[0];
            revision.ItemsSource = pinned.Select(f => ChoiceLabel(f, pinned)).Distinct().ToArray();
            var last = MeetingReview.History(note).LastOrDefault(item => item.Evidence != null);
            revision.Text = last != null ? ChoiceLabel(last.Evidence, pinned) :
                pinned.Length == 1 ? ChoiceLabel(pinned[0], pinned) : "";
            revision.ToolTip = "고정한 도면을 선택하거나 R02처럼 판본을 입력하세요.";
            return CalculatorUi.Row(CalculatorUi.Field("다음 회신 확인일", due), CalculatorUi.Field("검토 판본 · 선택", revision));
        }

        private static string ChoiceLabel(MeetingEvidence file, MeetingEvidence[] pinned)
        {
            var label = MeetingReview.EvidenceLabel(file);
            var variants = pinned.Where(f => MeetingReview.EvidenceLabel(f) == label).Select(f => f.Digest ?? "")
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (variants.Length < 2) return label;
            if (String.IsNullOrEmpty(file.Digest)) return label + " · 해시 미기록";
            var prefix = file.Digest.Substring(0, Math.Min(10, file.Digest.Length));
            var id = variants.Count(v => v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) > 1 ? file.Digest : prefix;
            return label + " · " + id;
        }

        private static MeetingEvidence SelectedEvidence(MeetingRecord note, string value)
        {
            var text = (value ?? "").Trim();
            if (text.Length == 0) return null;
            var pinned = note.Files ?? new MeetingEvidence[0];
            var selected = pinned.FirstOrDefault(f => ChoiceLabel(f, pinned) == text);
            if (selected != null) return selected;
            var matches = pinned.Where(f => MeetingReview.EvidenceLabel(f) == text || f.Revision == text).ToArray();
            if (matches.Length > 1) throw new PlannerInputException("같은 판본명이 여러 개입니다. 검토 판본 목록에서 도면을 선택하세요.");
            return matches.Length == 1 ? matches[0] : new MeetingEvidence { Revision = text };
        }
    }
}
